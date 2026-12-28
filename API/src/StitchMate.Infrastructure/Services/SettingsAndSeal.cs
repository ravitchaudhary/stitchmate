using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;
using StitchMate.Infrastructure.Persistence;

namespace StitchMate.Infrastructure.Services;

public class AuditOptions
{
    /// <summary>Secret used to seal audit entries. Falls back to a key derived from Jwt:Key. Do not rotate casually: entries sealed with the old key will read as tampered.</summary>
    public string SealKey { get; set; } = "";
}

/// <summary>Settings are read often (every payment, every measurement save), so they are cached briefly and refreshed after an admin change.</summary>
public class DbSettings(IServiceScopeFactory scopes, ISecretProtector secrets) : ISettings
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, string>? _cache;
    private DateTime _loadedAt;

    public void Invalidate() => _cache = null;

    private async Task<Dictionary<string, string>> LoadAsync(CancellationToken ct)
    {
        var c = _cache;
        if (c != null && DateTime.UtcNow - _loadedAt < Ttl) return c;
        await _gate.WaitAsync(ct);
        try
        {
            if (_cache != null && DateTime.UtcNow - _loadedAt < Ttl) return _cache;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            _cache = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
            _loadedAt = DateTime.UtcNow;
            return _cache;
        }
        finally { _gate.Release(); }
    }

    public async Task<T> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var all = await LoadAsync(ct);
        var def = SettingsCatalog.Find(key);
        var raw = all.GetValueOrDefault(key);
        if (def?.Kind == "secret") return (T)Convert.ChangeType(raw == null ? "" : secrets.Unprotect(raw), typeof(T), CultureInfo.InvariantCulture);
        if (raw == null || (def != null && SettingsCatalog.Validate(def, raw) != null)) raw = def?.Default ?? throw new InvalidOperationException($"Unknown setting '{key}'.");
        return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
    }
}

public class AuditSealer : IAuditSealer
{
    private readonly byte[] _key;
    public AuditSealer(IOptions<AuditOptions> audit, IOptions<JwtOptions> jwt)
    {
        var secret = string.IsNullOrWhiteSpace(audit.Value.SealKey) ? jwt.Value.Key : audit.Value.SealKey;
        _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes("stitchmate.audit.seal.v1"));
    }

    // Ticks (not a formatted date) so the value is identical whether read from memory or from SQL Server.
    private static string Canon(AuditLog a) => string.Join('|', a.Id, a.CreatedAtUtc.Ticks, a.UserId, a.UserRole, a.Action, a.EntityName, a.EntityId, a.OldValues, a.NewValues, a.Reason, a.CorrelationId, a.IpAddress);

    public string? Seal(AuditLog a) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(Canon(a)))).ToLowerInvariant();

    public bool Verify(AuditLog a) => a.Seal != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Seal(a)!), Encoding.UTF8.GetBytes(a.Seal));
}

/// <summary>Reads the admin's customised notification wording (cached briefly), falling back to the catalogue default.</summary>
public class DbNotificationTemplates(IServiceScopeFactory scopes) : INotificationTemplates
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, ResolvedTemplate>? _cache;
    private DateTime _loadedAt;

    public void Invalidate() => _cache = null;

    private async Task<Dictionary<string, ResolvedTemplate>> LoadAsync(CancellationToken ct)
    {
        var c = _cache;
        if (c != null && DateTime.UtcNow - _loadedAt < Ttl) return c;
        await _gate.WaitAsync(ct);
        try
        {
            if (_cache != null && DateTime.UtcNow - _loadedAt < Ttl) return _cache;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            _cache = await db.NotificationTemplates.AsNoTracking().ToDictionaryAsync(t => t.Key, t => new ResolvedTemplate(t.Title, t.Body, t.IsEnabled, t.SmsEnabled), ct);
            _loadedAt = DateTime.UtcNow;
            return _cache;
        }
        finally { _gate.Release(); }
    }

    public async Task<ResolvedTemplate> ResolveAsync(string key, CancellationToken ct = default)
    {
        var def = TemplateCatalog.Find(key) ?? throw new InvalidOperationException($"Unknown notification template '{key}'.");
        return (await LoadAsync(ct)).TryGetValue(key, out var t) ? t : new ResolvedTemplate(def.Title, def.Body, true, true);
    }
}

/// <summary>Role permissions and live user status, cached for a few seconds so authorisation does not hit the database on every request.</summary>
public class DbPermissionService(IServiceScopeFactory scopes) : IPermissionService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UserTtl = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<UserRole, HashSet<string>>? _roles;
    private DateTime _loadedAt;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (UserRole Role, bool Active, DateTime At)> _users = new();

    public void InvalidateRoles() => _roles = null;
    public void InvalidateUser(Guid userId) => _users.TryRemove(userId, out _);

    private async Task<Dictionary<UserRole, HashSet<string>>> LoadAsync(CancellationToken ct)
    {
        var c = _roles;
        if (c != null && DateTime.UtcNow - _loadedAt < Ttl) return c;
        await _gate.WaitAsync(ct);
        try
        {
            if (_roles != null && DateTime.UtcNow - _loadedAt < Ttl) return _roles;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.RolePermissions.AsNoTracking().ToListAsync(ct);
            var map = new Dictionary<UserRole, HashSet<string>>();
            foreach (var d in PermissionCatalog.Roles)
            {
                if (d.Kind == "fixed") { map[d.Role] = []; continue; }
                var set = PermissionCatalog.Defaults(d.Role).ToHashSet();
                if (d.Kind == "configurable")
                    foreach (var o in rows.Where(r => r.Role == d.Role))
                    {
                        var def = PermissionCatalog.Find(o.Permission);
                        if (def == null || def.AdminOnly) continue;
                        if (o.Granted) set.Add(o.Permission); else set.Remove(o.Permission);
                    }
                map[d.Role] = set;
            }
            _roles = map; _loadedAt = DateTime.UtcNow;
            return map;
        }
        finally { _gate.Release(); }
    }

    public async Task<HashSet<string>> ForRoleAsync(UserRole role, CancellationToken ct = default) => (await LoadAsync(ct)).TryGetValue(role, out var s) ? s : [];

    public async Task<(UserRole Role, bool Active)?> LiveUserAsync(Guid userId, CancellationToken ct = default)
    {
        if (_users.TryGetValue(userId, out var c) && DateTime.UtcNow - c.At < UserTtl) return (c.Role, c.Active);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.Role, x.IsActive }).FirstOrDefaultAsync(ct);
        if (u == null) return null;
        _users[userId] = (u.Role, u.IsActive, DateTime.UtcNow);
        return (u.Role, u.IsActive);
    }
}

public class DeliveryCode(IOptions<JwtOptions> jwt) : IDeliveryCode
{
    private readonly byte[] _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(jwt.Value.Key), Encoding.UTF8.GetBytes("stitchmate.delivery.code.v1"));

    public string For(Guid deliveryId)
    {
        var h = HMACSHA256.HashData(_key, deliveryId.ToByteArray());
        return (BitConverter.ToUInt32(h, 0) % 1_000_000).ToString("D6");
    }
}

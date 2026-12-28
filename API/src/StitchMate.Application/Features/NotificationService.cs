using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record RegisterDeviceRequest(string Token, string Platform, string App);
public record UnregisterDeviceRequest(string Token);
public record NotificationDto(Guid Id, NotificationType Type, string Title, string Body, string? DataJson, DateTime CreatedAtUtc, bool IsRead, string? Channels = null);
public record NotificationPrefs(bool PushEnabled, bool SmsEnabled);

/// <summary>Inbox, device-token and preference management for the signed-in user.</summary>
public partial class NotificationService(IAppDbContext db, ICurrentUser user)
{
    [GeneratedRegex(@"^Expo(nent)?PushToken\[[A-Za-z0-9_\-]{10,60}\]$")] private static partial Regex ExpoToken();

    public async Task RegisterDeviceAsync(RegisterDeviceRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        if (!ExpoToken().IsMatch(r.Token ?? "")) throw new AppException("Invalid push token.");
        var t = await db.DeviceTokens.FirstOrDefaultAsync(x => x.Token == r.Token, ct);
        // A token belongs to one device. If another account used it before (shared phone), re-assign so they stop receiving.
        if (t is null) db.DeviceTokens.Add(new DeviceToken { UserId = uid, Token = r.Token!, Platform = Trim(r.Platform), App = Trim(r.App) });
        else { t.UserId = uid; t.Platform = Trim(r.Platform); t.App = Trim(r.App); t.LastSeenUtc = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct);
    }

    public async Task UnregisterDeviceAsync(string token, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var t = await db.DeviceTokens.FirstOrDefaultAsync(x => x.Token == token && x.UserId == uid, ct);
        if (t is null) return;
        t.IsDeleted = true; t.Token = $"removed-{t.Id}"; // token column is unique; free it up for re-registration
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<NotificationDto>> ListAsync(bool unreadOnly, int page, int pageSize, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 5, 100);
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == uid);
        if (unreadOnly) q = q.Where(n => n.ReadAtUtc == null);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Body, n.DataJson, n.CreatedAtUtc, n.ReadAtUtc != null, n.Channels)).ToListAsync(ct);
        return new PagedResult<NotificationDto>(items, total, page, pageSize);
    }

    public async Task<int> UnreadCountAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        return await db.Notifications.CountAsync(n => n.UserId == uid && n.ReadAtUtc == null, ct);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct) ?? throw AppException.NotFound("Notification");
        n.ReadAtUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        foreach (var n in await db.Notifications.Where(x => x.UserId == uid && x.ReadAtUtc == null).ToListAsync(ct)) n.ReadAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<NotificationPrefs> GetPrefsAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == uid, ct);
        return new NotificationPrefs(u.PushEnabled, u.SmsEnabled);
    }

    public async Task<NotificationPrefs> SetPrefsAsync(NotificationPrefs p, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var u = await db.Users.FirstAsync(x => x.Id == uid, ct);
        u.PushEnabled = p.PushEnabled; u.SmsEnabled = p.SmsEnabled;
        await db.SaveChangesAsync(ct);
        return p;
    }

    private static string Trim(string? s) => (s ?? "").Trim()[..Math.Min((s ?? "").Trim().Length, 30)];
}

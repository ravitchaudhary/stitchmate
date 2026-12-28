using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record AuditFilter(string? From, string? To, Guid? UserId, string? Role, string? Action, string? Entity, string? EntityId, string? Category, string? Q);
public record AuditRow(Guid Id, DateTime AtUtc, Guid? UserId, string? UserName, string? Role, string Action, string EntityName, string? EntityId, string Summary, string? Reason, string? IpAddress, string Integrity);
public record AuditChange(string Field, string? Old, string? New);
public record AuditDetail(AuditRow Row, List<AuditChange> Changes, string? RawOld, string? RawNew, string? CorrelationId);
public record AuditUser(Guid Id, string Name);
public record AuditFacets(List<string> Actions, List<string> Entities, List<string> Roles, List<AuditUser> Users);
public record IntegrityResult(int Checked, int Ok, int Tampered, int Unsealed, List<Guid> TamperedIds, DateTime FromUtc, DateTime ToUtc);

/// <summary>Read side of the audit trail. The trail itself is append-only and sealed; nothing here can change it.</summary>
public class AuditService(IAppDbContext db, ICurrentUser user, IAuditSealer sealer)
{
    private const int IstMinutes = 330;
    public static readonly string[] SecurityActions = ["LoginSucceeded", "LoginFailed", "Logout", "PasswordReset", "SessionsRevoked", "RefreshTokenReuse"];
    private static readonly string[] CatalogEntities = ["Garment", "GarmentCategory", "DesignOption", "MeasurementMaster", "FabricVariant", "FabricType", "FabricBrand", "FabricCategory", "ConsumptionRule", "ServiceArea", "GeoCountry", "GeoState", "GeoDistrict", "GeoCity", "Banner"];

    private static (DateTime? Start, DateTime? End) Bounds(string? from, string? to)
    {
        DateTime? start = null, end = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (!DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)) throw new AppException("Invalid start date.");
            start = DateTime.SpecifyKind(f, DateTimeKind.Utc).AddMinutes(-IstMinutes);
        }
        if (!string.IsNullOrWhiteSpace(to))
        {
            if (!DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) throw new AppException("Invalid end date.");
            end = DateTime.SpecifyKind(t.AddDays(1), DateTimeKind.Utc).AddMinutes(-IstMinutes);
        }
        if (start > end) throw new AppException("The start date must be on or before the end date.");
        return (start, end);
    }

    private IQueryable<AuditLog> Filter(AuditFilter f)
    {
        var q = db.AuditLogs.AsNoTracking().AsQueryable();
        var (start, end) = Bounds(f.From, f.To);
        if (start != null) q = q.Where(a => a.CreatedAtUtc >= start);
        if (end != null) q = q.Where(a => a.CreatedAtUtc < end);
        if (f.UserId != null) q = q.Where(a => a.UserId == f.UserId);
        if (!string.IsNullOrWhiteSpace(f.Role)) q = q.Where(a => a.UserRole == f.Role);
        if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(a => a.Action == f.Action);
        if (!string.IsNullOrWhiteSpace(f.Entity)) q = q.Where(a => a.EntityName == f.Entity);
        if (!string.IsNullOrWhiteSpace(f.EntityId)) q = q.Where(a => a.EntityId == f.EntityId);
        if (!string.IsNullOrWhiteSpace(f.Category))
        {
            q = f.Category switch
            {
                "security" => q.Where(a => SecurityActions.Contains(a.Action)),
                "catalog" => q.Where(a => CatalogEntities.Contains(a.EntityName) || a.Action == "GarmentMeasurementsChanged"),
                "people" => q.Where(a => a.EntityName == "AppUser" || a.EntityName == "RolePermission" || a.EntityName == "StaffProfile" || a.Action.StartsWith("Staff") || a.Action.StartsWith("Customer") || a.Action == "PasswordReset" || a.Action == "SessionsRevoked"),
                "orders" => q.Where(a => a.EntityName == "StitchingOrder" || a.EntityName == "VisitTask" || a.Action == "OrderStatusChanged" || a.Action == "VerificationExceptionApproved"),
                "measurements" => q.Where(a => a.EntityName == "MeasurementSetVersion" || a.Action.StartsWith("Measurement")),
                "payments" => q.Where(a => a.EntityName == "PaymentTransaction"),
                "settings" => q.Where(a => a.EntityName == "SystemSetting" || a.EntityName == "NotificationTemplate"),
                "photos" => q.Where(a => a.EntityName == "Attachment"),
                _ => q,
            };
        }
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var t = f.Q.Trim();
            q = q.Where(a => a.Action.Contains(t) || a.EntityName.Contains(t) || (a.EntityId != null && a.EntityId.Contains(t)) || (a.Reason != null && a.Reason.Contains(t)) || (a.NewValues != null && a.NewValues.Contains(t)) || (a.OldValues != null && a.OldValues.Contains(t)));
        }
        return q;
    }

    public async Task<PagedResult<AuditRow>> SearchAsync(AuditFilter f, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 5, 200);
        var q = Filter(f);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(a => a.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<AuditRow>(await ToRowsAsync(rows, ct), total, page, pageSize);
    }

    public async Task<AuditDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var a = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Audit entry");
        var row = (await ToRowsAsync([a], ct))[0];
        return new AuditDetail(row, Changes(a), a.OldValues, a.NewValues, a.CorrelationId);
    }

    public async Task<AuditFacets> FacetsAsync(CancellationToken ct)
    {
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync(ct);
        var entities = await db.AuditLogs.AsNoTracking().Select(a => a.EntityName).Distinct().OrderBy(a => a).ToListAsync(ct);
        var roles = await db.AuditLogs.AsNoTracking().Where(a => a.UserRole != null).Select(a => a.UserRole!).Distinct().OrderBy(a => a).ToListAsync(ct);
        var ids = await db.AuditLogs.AsNoTracking().Where(a => a.UserId != null).Select(a => a.UserId!.Value).Distinct().Take(500).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName).Select(u => new AuditUser(u.Id, u.FullName)).ToListAsync(ct);
        return new AuditFacets(actions, entities, roles, users);
    }

    /// <summary>Recomputes the seal of every entry in the range. A mismatch means the row was edited after it was written.</summary>
    public async Task<IntegrityResult> VerifyAsync(string? from, string? to, CancellationToken ct)
    {
        var (s, e) = Bounds(from, to);
        var end = e ?? DateTime.UtcNow.AddDays(1);
        var start = s ?? end.AddDays(-31);
        if ((end - start).TotalDays > 400) throw new AppException("Choose a range of at most one year.");
        int checkedN = 0, ok = 0, bad = 0, unsealed = 0; var badIds = new List<Guid>();
        var q = db.AuditLogs.AsNoTracking().Where(a => a.CreatedAtUtc >= start && a.CreatedAtUtc < end).OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id);
        for (var skip = 0; skip < 100_000; skip += 1000)
        {
            var chunk = await q.Skip(skip).Take(1000).ToListAsync(ct);
            if (chunk.Count == 0) break;
            foreach (var a in chunk)
            {
                checkedN++;
                if (a.Seal == null) unsealed++;
                else if (sealer.Verify(a)) ok++;
                else { bad++; if (badIds.Count < 50) badIds.Add(a.Id); }
            }
        }
        if (bad > 0) { db.AuditLogs.Add(new AuditLog { Action = "AuditTamperDetected", EntityName = nameof(AuditLog), NewValues = $"{bad} altered entr{(bad == 1 ? "y" : "ies")} between {start:u} and {end:u}" }); await db.SaveChangesAsync(ct); }
        return new IntegrityResult(checkedN, ok, bad, unsealed, badIds, start, end);
    }

    /// <summary>CSV of the filtered trail (max 10,000 rows). Exporting is itself recorded.</summary>
    public async Task<(byte[] Bytes, int Count)> ExportCsvAsync(AuditFilter f, CancellationToken ct)
    {
        var rows = await Filter(f).OrderByDescending(a => a.CreatedAtUtc).Take(10_000).ToListAsync(ct);
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        static string Esc(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v; // spreadsheet formula injection
            return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
        var sb = new StringBuilder("﻿");
        sb.Append("When (UTC),User,Role,Action,Entity,Entity id,Changes,Reason,IP address,Correlation id,Integrity\r\n");
        foreach (var a in rows)
        {
            var changes = string.Join("; ", Changes(a).Select(c => $"{c.Field}: {c.Old ?? "∅"} → {c.New ?? "∅"}"));
            sb.Append(string.Join(',', Esc(a.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss")), Esc(a.UserId is { } u ? names.GetValueOrDefault(u) : null), Esc(a.UserRole), Esc(a.Action), Esc(a.EntityName), Esc(a.EntityId),
                Esc(changes), Esc(a.Reason), Esc(a.IpAddress), Esc(a.CorrelationId), Esc(a.Seal == null ? "unsealed" : sealer.Verify(a) ? "ok" : "TAMPERED"))).Append("\r\n");
        }
        db.AuditLogs.Add(new AuditLog { Action = "AuditExported", EntityName = nameof(AuditLog), NewValues = $"{rows.Count} rows; filter: {JsonSerializer.Serialize(f)}" });
        await db.SaveChangesAsync(ct);
        return (Encoding.UTF8.GetBytes(sb.ToString()), rows.Count);
    }

    // ---------------------------------------------------------------- helpers
    private async Task<List<AuditRow>> ToRowsAsync(List<AuditLog> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(a => new AuditRow(a.Id, a.CreatedAtUtc, a.UserId, a.UserId is { } u ? names.GetValueOrDefault(u) : null, a.UserRole, a.Action, a.EntityName, a.EntityId, Summary(a), a.Reason, a.IpAddress,
            a.Seal == null ? "unsealed" : sealer.Verify(a) ? "ok" : "tampered")).ToList();
    }

    private static Dictionary<string, string?>? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString());
        }
        catch (JsonException) { return null; }
    }

    private static List<AuditChange> Changes(AuditLog a)
    {
        var o = Parse(a.OldValues); var n = Parse(a.NewValues);
        if (o == null && n == null) return [];
        var keys = (o?.Keys ?? Enumerable.Empty<string>()).Union(n?.Keys ?? Enumerable.Empty<string>()).ToList();
        return keys.Select(k => new AuditChange(k, o?.GetValueOrDefault(k), n?.GetValueOrDefault(k))).ToList();
    }

    private static string Human(string s) => System.Text.RegularExpressions.Regex.Replace(s, "([a-z])([A-Z])", "$1 $2");

    private static string Summary(AuditLog a)
    {
        var n = Parse(a.NewValues); var o = Parse(a.OldValues);
        var label = new[] { "Name", "Label", "FullName", "Sku", "Code" }.Select(k => n?.GetValueOrDefault(k) ?? o?.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        switch (a.Action)
        {
            case "Created": return $"Created {Human(a.EntityName)}{(label != null ? $" “{label}”" : "")}";
            case "Deleted": return $"Deleted {Human(a.EntityName)}{(label != null ? $" “{label}”" : "")}";
            case "Updated" when n != null: return $"Changed {string.Join(", ", n.Keys.Take(4))}{(n.Count > 4 ? $" +{n.Count - 4} more" : "")}{(label != null ? $" on “{label}”" : "")}";
        }
        if (a.Action == "SettingsChanged" && n != null) return $"Changed {string.Join(", ", n.Keys.Take(4))}";
        if (a.Action is "LoginFailed" or "LoginSucceeded" or "Logout") return a.Reason ?? Human(a.Action);
        var raw = a.NewValues ?? a.Reason;
        return raw == null ? Human(a.Action) : raw.Length > 90 ? raw[..90] + "…" : raw;
    }
}

public record SettingDto(string Key, string Group, string Label, string Description, string Kind, string? Unit, string Value, string Default, bool IsDefault, decimal? Min, decimal? Max);
public record UpdateSettingsRequest(Dictionary<string, string> Values, string Reason);
public record TestEmailRequest(string? To);

public class SettingsService(IAppDbContext db, ISettings settings, ICurrentUser user, OrderService orders, ISecretProtector secrets, IEmailSender email)
{
    public async Task<List<SettingDto>> ListAsync(CancellationToken ct)
    {
        var stored = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        return SettingsCatalog.All.Select(d =>
        {
            if (d.Kind == "secret") { var set = stored.TryGetValue(d.Key, out var enc) && !string.IsNullOrEmpty(enc); var shown = set ? SettingsCatalog.SecretMask : ""; return new SettingDto(d.Key, d.Group, d.Label, d.Description, d.Kind, d.Unit, shown, "", !set, null, null); }
            var v = stored.TryGetValue(d.Key, out var x) && SettingsCatalog.Validate(d, x) == null ? x : d.Default;
            return new SettingDto(d.Key, d.Group, d.Label, d.Description, d.Kind, d.Unit, v, d.Default, v == d.Default, d.Min, d.Max);
        }).ToList();
    }

    /// <summary>Validates every value, applies only the ones that changed, and records one audit entry with old values, new values and the reason.</summary>
    public async Task<List<SettingDto>> UpdateAsync(UpdateSettingsRequest r, CancellationToken ct)
    {
        user.RequireUserId();
        if (string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Trim().Length < 3) throw new AppException("Please say why you are changing these settings.");
        if (r.Values.Count == 0) throw new AppException("Nothing to save.");

        var errors = new List<string>();
        foreach (var (key, value) in r.Values)
        {
            var def = SettingsCatalog.Find(key);
            if (def is null) { errors.Add($"Unknown setting '{key}'."); continue; }
            if (SettingsCatalog.Validate(def, value.Trim()) is { } err) errors.Add(err);
        }
        if (errors.Count > 0) throw new AppException(string.Join(" ", errors));

        var warn = r.Values.TryGetValue("orders.ageing_warn_days", out var w) ? int.Parse(w) : await settings.GetAsync<int>("orders.ageing_warn_days", ct);
        var crit = r.Values.TryGetValue("orders.ageing_critical_days", out var c) ? int.Parse(c) : await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        if (warn >= crit) throw new AppException("The ageing warning must be lower than the critical threshold.");
        if (r.Values.TryGetValue("email.from_address", out var fromAddr) && fromAddr.Trim().Length > 0 && !System.Net.Mail.MailAddress.TryCreate(fromAddr.Trim(), out _)) throw new AppException("The sender email address is not valid.");

        var rows = await db.SystemSettings.ToDictionaryAsync(s => s.Key, ct);
        var oldV = new Dictionary<string, string>(); var newV = new Dictionary<string, string>();
        foreach (var (key, raw) in r.Values)
        {
            var value = raw.Trim();
            var def = SettingsCatalog.Find(key)!;
            var secret = def.Kind == "secret";
            if (secret && value == SettingsCatalog.SecretMask) continue; // the saved password was left as it is
            var current = rows.TryGetValue(key, out var row) ? row.Value : def.Default;
            if (secret ? current.Length == 0 && value.Length == 0 : current == value) continue;
            // Passwords never go into the audit log, in any form.
            oldV[key] = secret ? (current.Length > 0 ? "(saved)" : "") : current; newV[key] = secret ? (value.Length > 0 ? "(changed)" : "(removed)") : value;
            var toStore = secret && value.Length > 0 ? secrets.Protect(value) : value;
            if (row is null) db.SystemSettings.Add(new SystemSetting { Key = key, Value = toStore }); else row.Value = toStore;
        }
        if (newV.Count == 0) return await ListAsync(ct);

        db.AuditLogs.Add(new AuditLog { Action = "SettingsChanged", EntityName = nameof(SystemSetting), OldValues = JsonSerializer.Serialize(oldV), NewValues = JsonSerializer.Serialize(newV), Reason = r.Reason.Trim() });
        await db.SaveChangesAsync(ct);
        settings.Invalidate();
        // No deposit required any more: orders that were waiting for one are confirmed now.
        if (newV.TryGetValue("pricing.deposit_percent", out var dep) && decimal.TryParse(dep, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) && d <= 0)
            await orders.ConfirmPendingOrdersAsync(ct);
        return await ListAsync(ct);
    }

    /// <summary>Sends a test message with the saved mail settings, so the admin can see at once whether they work.</summary>
    public async Task SendTestEmailAsync(string? to, CancellationToken ct)
    {
        user.RequireUserId();
        var addr = (to ?? "").Trim();
        if (!System.Net.Mail.MailAddress.TryCreate(addr, out _)) throw new AppException("Enter a valid email address to send the test to.");
        if (!await email.IsConfiguredAsync(ct)) throw new AppException("Switch on Send emails and fill in the mail server and sender address first, and save.");
        await email.SendAsync(addr, "StitchMate test email", "<div style=\"font-family:Arial,sans-serif\"><h2 style=\"color:#14233f\">StitchMate</h2><p>This is a test email. Your mail settings work.</p></div>", ct);
    }
}

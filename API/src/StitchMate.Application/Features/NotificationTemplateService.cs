using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record TemplateVarDto(string Name, string Description, string Example);
public record TemplateDto(string Key, string Name, string Description, string Audience, string Title, string Body, string DefaultTitle, string DefaultBody, bool IsEnabled,
    bool SmsAvailable, bool SmsEnabled, string? SmsText, string? SmsProviderKey, bool IsCustomised, List<TemplateVarDto> Variables, int Sent7d, DateTime? ChangedAtUtc);
public record UpdateTemplateRequest(string Title, string Body, bool IsEnabled, bool SmsEnabled);
public record TemplateTestResult(string Title, string Body);

/// <summary>Admin management of notification wording. Customisations are stored as overrides; no override means the catalogue default.</summary>
public class NotificationTemplateService(IAppDbContext db, ICurrentUser user, INotificationTemplates templates, INotificationSender sender)
{
    public async Task<List<TemplateDto>> ListAsync(CancellationToken ct)
    {
        var rows = await db.NotificationTemplates.AsNoTracking().ToDictionaryAsync(t => t.Key, ct);
        var since = DateTime.UtcNow.AddDays(-7);
        var sent = await db.Notifications.AsNoTracking().Where(n => n.TemplateKey != null && n.CreatedAtUtc >= since)
            .GroupBy(n => n.TemplateKey!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return TemplateCatalog.All.Select(d => ToDto(d, rows.GetValueOrDefault(d.Key), sent.GetValueOrDefault(d.Key))).ToList();
    }

    private static TemplateDto ToDto(TemplateDef d, NotificationTemplate? row, int sent)
    {
        var title = row?.Title ?? d.Title; var body = row?.Body ?? d.Body; var enabled = row?.IsEnabled ?? true; var sms = d.Sms == null ? false : row?.SmsEnabled ?? true;
        var custom = row != null && (title != d.Title || body != d.Body || !enabled || (d.Sms != null && !sms));
        return new TemplateDto(d.Key, d.Name, d.Description, d.Audience, title, body, d.Title, d.Body, enabled, d.Sms != null, sms, d.Sms?.Text, d.Sms?.ProviderKey, custom,
            d.Vars.Select(v => new TemplateVarDto(v.Name, v.Description, v.Example)).ToList(), sent, row?.UpdatedAtUtc ?? row?.CreatedAtUtc);
    }

    public async Task<TemplateDto> UpdateAsync(string key, UpdateTemplateRequest r, CancellationToken ct)
    {
        user.RequireUserId();
        var def = TemplateCatalog.Find(key) ?? throw AppException.NotFound("Notification template");
        var title = (r.Title ?? "").Trim(); var body = (r.Body ?? "").Trim();
        if (TemplateCatalog.Validate(def, title, body) is { } err) throw new AppException(err);
        var smsEnabled = def.Sms == null || r.SmsEnabled; // events without an SMS have nothing to switch

        var row = await db.NotificationTemplates.FirstOrDefaultAsync(t => t.Key == key, ct);
        var isDefault = title == def.Title && body == def.Body && r.IsEnabled && smsEnabled;
        if (isDefault) { if (row != null) db.NotificationTemplates.Remove(row); row = null; }   // back to defaults: keep the table tidy
        else if (row is null) db.NotificationTemplates.Add(row = new NotificationTemplate { Key = key, Title = title, Body = body, IsEnabled = r.IsEnabled, SmsEnabled = smsEnabled });
        else { row.Title = title; row.Body = body; row.IsEnabled = r.IsEnabled; row.SmsEnabled = smsEnabled; }

        await db.SaveChangesAsync(ct);
        templates.Invalidate();
        return (await ListAsync(ct)).First(t => t.Key == key);
    }

    public async Task<TemplateDto> ResetAsync(string key, CancellationToken ct)
    {
        user.RequireUserId();
        if (TemplateCatalog.Find(key) is null) throw AppException.NotFound("Notification template");
        var row = await db.NotificationTemplates.FirstOrDefaultAsync(t => t.Key == key, ct);
        if (row != null) { db.NotificationTemplates.Remove(row); await db.SaveChangesAsync(ct); templates.Invalidate(); }
        return (await ListAsync(ct)).First(t => t.Key == key);
    }

    /// <summary>Sends the saved wording, filled with sample values, to the admin's own inbox and phone. Never reaches customers, and is not counted in the volume figures.</summary>
    public async Task<TemplateTestResult> TestAsync(string key, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var def = TemplateCatalog.Find(key) ?? throw AppException.NotFound("Notification template");
        var t = await templates.ResolveAsync(key, ct);
        var ex = TemplateCatalog.Examples(def);
        var title = "[Test] " + TemplateCatalog.Render(t.Title, ex); var body = TemplateCatalog.Render(t.Body, ex);
        await sender.NotifyAsync(new NotifyRequest(uid, def.Type, title, body, new Dictionary<string, string> { ["type"] = def.Type.ToString() }), ct);
        return new TemplateTestResult(title, body);
    }
}

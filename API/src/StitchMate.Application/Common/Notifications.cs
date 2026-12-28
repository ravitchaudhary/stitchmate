using Microsoft.EntityFrameworkCore;
using StitchMate.Domain.Common;

namespace StitchMate.Application.Common;

/// <summary>An SMS is always template-based (India DLT rules): a template key + variables. <c>Text</c> is the dev/log rendering.</summary>
public record SmsMessage(string TemplateKey, IReadOnlyDictionary<string, string> Vars, string Text);

/// <param name="Data">Small routing payload (ids only) delivered with the push so the app can deep-link. Never put personal data here.</param>
public record NotifyRequest(Guid UserId, NotificationType Type, string Title, string Body, IReadOnlyDictionary<string, string>? Data = null, SmsMessage? Sms = null, string? TemplateKey = null);

public record PushMessage(string Token, string Title, string Body, IReadOnlyDictionary<string, string> Data);

public interface INotificationSender
{
    /// <summary>Queues a notification (in-app inbox + push, plus SMS when supplied and permitted). Never throws and never blocks on providers.</summary>
    Task NotifyAsync(NotifyRequest request, CancellationToken ct = default);
    Task SendAsync(Guid userId, string title, string body, CancellationToken ct);
    /// <summary>Transactional OTP: sent immediately, ignores user preferences.</summary>
    Task SendOtpAsync(string phone, string otp, CancellationToken ct);
}

public interface IEmailSender
{
    /// <summary>Sends one HTML email. Throws when the mail server refuses it.</summary>
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct);
    /// <summary>True when the admin has switched email on and filled in the mail server and sender (Settings > Email).</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);
    /// <summary>Configured, or running in development where mails are only logged.</summary>
    Task<bool> IsReadyAsync(CancellationToken ct);
    /// <summary>Whether customers must verify their email before ordering. Off until email is really set up, so nobody is locked out by a code that can never arrive.</summary>
    Task<bool> RequireVerifiedAsync(CancellationToken ct);
}

public interface IPushSender
{
    /// <summary>Returns tokens the provider reports as no longer valid so they can be removed.</summary>
    Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct);
}

public interface ISmsSender
{
    Task SendAsync(string phone, SmsMessage message, CancellationToken ct);
}

/// <summary>
/// Finds recipients and sends a notification from its template (the admin's customised wording, or the catalogue default).
/// Templates only allow safe placeholders, so no measurements or amounts can end up in a push or SMS.
/// </summary>
public class Notifier(IAppDbContext db, INotificationSender sender, INotificationTemplates templates)
{
    private static string Ist(DateTime utc) => (DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddMinutes(330)).ToString("dd MMM, hh:mm tt") + " IST";
    public static string When(DateTime utc) => Ist(utc);

    /// <summary>Notify the customer who owns the order. The {order} placeholder is filled automatically.</summary>
    public async Task CustomerAsync(Guid orderId, string key, Dictionary<string, string>? vars = null, string? visitId = null)
    {
        var o = await db.Orders.AsNoTracking().Where(x => x.Id == orderId).Select(x => new { x.OrderNumber, UserId = x.Customer!.UserId }).FirstOrDefaultAsync();
        if (o is null) return;
        var v = new Dictionary<string, string>(vars ?? []) { ["order"] = o.OrderNumber };
        var data = new Dictionary<string, string> { ["orderId"] = orderId.ToString() };
        if (visitId != null) data["visitId"] = visitId;
        await SendAsync(o.UserId, key, v, data);
    }

    public Task UserAsync(Guid userId, string key, Dictionary<string, string> vars, Dictionary<string, string>? data = null) => SendAsync(userId, key, vars, data);

    public async Task RolesAsync(UserRole[] roles, string key, Dictionary<string, string> vars, Dictionary<string, string>? data = null)
    {
        var ids = await db.Users.AsNoTracking().Where(u => u.IsActive && roles.Contains(u.Role)).Select(u => u.Id).ToListAsync();
        foreach (var id in ids) await SendAsync(id, key, vars, data);
    }

    private async Task SendAsync(Guid userId, string key, Dictionary<string, string> vars, Dictionary<string, string>? data)
    {
        var def = TemplateCatalog.Find(key) ?? throw new InvalidOperationException($"Unknown notification template '{key}'.");
        var t = await templates.ResolveAsync(key);
        if (!t.Enabled) return; // an admin switched this notification off
        var d = new Dictionary<string, string>(data ?? []) { ["type"] = def.Type.ToString() };
        SmsMessage? sms = def.Sms != null && t.SmsEnabled
            ? new SmsMessage(def.Sms.ProviderKey, def.Sms.ProviderVars.ToDictionary(kv => kv.Key, kv => vars.GetValueOrDefault(kv.Value, "")), TemplateCatalog.Render(def.Sms.Text, vars))
            : null;
        await sender.NotifyAsync(new NotifyRequest(userId, def.Type, TemplateCatalog.Render(t.Title, vars), TemplateCatalog.Render(t.Body, vars), d, sms, key));
    }
}

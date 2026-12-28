using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;
using StitchMate.Domain.Entities;
using StitchMate.Infrastructure.Persistence;

namespace StitchMate.Infrastructure.Services;

public class PushOptions { public string Provider { get; set; } = "Expo"; public string ExpoAccessToken { get; set; } = ""; }
public class SmsOptions
{
    /// <summary>"Log" (development only) or "Msg91".</summary>
    public string Provider { get; set; } = "Log";
    public string CountryCode { get; set; } = "91";
    public Msg91Options Msg91 { get; set; } = new();
}
public class Msg91Options
{
    public string AuthKey { get; set; } = "";
    /// <summary>Template key (e.g. "otp", "quotation_ready") -> DLT-approved MSG91 template id. Keys without an id are not sent.</summary>
    public Dictionary<string, string> Templates { get; set; } = new();
}

// ---------------------------------------------------------------- push
public class ExpoPushSender(HttpClient http, IOptions<PushOptions> opts, ILogger<ExpoPushSender> log) : IPushSender
{
    private sealed record Ticket([property: JsonPropertyName("status")] string? Status, [property: JsonPropertyName("message")] string? Message, [property: JsonPropertyName("details")] JsonElement? Details);
    private sealed record Response([property: JsonPropertyName("data")] List<Ticket>? Data);

    public async Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct)
    {
        var invalid = new List<string>();
        foreach (var chunk in messages.Chunk(100)) // Expo accepts up to 100 per request
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "push/send")
            {
                Content = JsonContent.Create(chunk.Select(m => new { to = m.Token, title = m.Title, body = m.Body, data = m.Data, sound = "default", priority = "high", channelId = "default" }))
            };
            if (!string.IsNullOrEmpty(opts.Value.ExpoAccessToken)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opts.Value.ExpoAccessToken);
            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Expo push returned {(int)res.StatusCode}");
            var body = await res.Content.ReadFromJsonAsync<Response>(ct);
            for (var i = 0; i < chunk.Length && body?.Data != null && i < body.Data.Count; i++)
            {
                var t = body.Data[i];
                if (t.Status == "ok") continue;
                var code = t.Details is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("error", out var e) ? e.GetString() : null;
                if (code == "DeviceNotRegistered") invalid.Add(chunk[i].Token);
                else log.LogWarning("Expo push ticket error {Code}: {Message}", code, t.Message);
            }
        }
        return invalid;
    }
}

public class NoopPushSender : IPushSender
{
    public Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
}

// ---------------------------------------------------------------- sms
internal static class Phone
{
    public static string Mask(string p) => p.Length > 4 ? new string('*', p.Length - 4) + p[^4..] : "****";
    public static string Normalize(string phone, string cc)
    {
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.Length == 10) return cc + d;
        if (d.Length == 11 && d.StartsWith('0')) return cc + d[1..];
        return d;
    }
}

public class Msg91SmsSender(HttpClient http, IOptions<SmsOptions> opts, ILogger<Msg91SmsSender> log) : ISmsSender
{
    public async Task SendAsync(string phone, SmsMessage m, CancellationToken ct)
    {
        var o = opts.Value;
        // DLT regulations require pre-approved templates, so free text is never sent.
        if (!o.Msg91.Templates.TryGetValue(m.TemplateKey, out var templateId) || string.IsNullOrWhiteSpace(templateId))
        { log.LogWarning("No MSG91 template configured for '{Key}'; SMS skipped", m.TemplateKey); return; }

        var recipient = new Dictionary<string, string> { ["mobiles"] = Phone.Normalize(phone, o.CountryCode) };
        foreach (var (k, v) in m.Vars) recipient[k] = v;
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/v5/flow") { Content = JsonContent.Create(new { template_id = templateId, short_url = "0", recipients = new[] { recipient } }) };
        req.Headers.Add("authkey", o.Msg91.AuthKey);
        using var res = await http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode || body.Contains("\"type\":\"error\"", StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException($"MSG91 rejected SMS ({(int)res.StatusCode})"); // body intentionally not logged: may contain the phone number
    }
}

/// <summary>Development only: writes the SMS to the log so flows can be tested without a provider.</summary>
public class LogSmsSender(ILogger<LogSmsSender> log) : ISmsSender
{
    public Task SendAsync(string phone, SmsMessage m, CancellationToken ct)
    { log.LogWarning("[DEV SMS] to {Phone} ({Key}): {Text}", Phone.Mask(phone), m.TemplateKey, m.Text); return Task.CompletedTask; }
}

// ---------------------------------------------------------------- queue + dispatcher
public class NotificationQueue { public Channel<NotifyRequest> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<NotifyRequest>(new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropOldest }); }

public class QueuedNotificationSender(NotificationQueue queue, ISmsSender sms, ILogger<QueuedNotificationSender> log) : INotificationSender
{
    public Task NotifyAsync(NotifyRequest r, CancellationToken ct = default) { queue.Channel.Writer.TryWrite(r); return Task.CompletedTask; }
    public Task SendAsync(Guid userId, string title, string body, CancellationToken ct) => NotifyAsync(new NotifyRequest(userId, StitchMate.Domain.Common.NotificationType.General, title, body), ct);

    public async Task SendOtpAsync(string phone, string otp, CancellationToken ct)
    {
        try { await sms.SendAsync(phone, new SmsMessage("otp", new Dictionary<string, string> { ["otp"] = otp }, $"{otp} is your StitchMate verification code. Do not share it."), ct); }
        catch (Exception ex) { log.LogError(ex, "OTP SMS failed"); throw new AppException("Could not send the OTP right now. Please try again.", 502); }
    }
}

/// <summary>Persists the inbox entry, then delivers push and SMS with retries. Runs outside the request so provider slowness never affects the API.</summary>
public class NotificationDispatcher(NotificationQueue queue, IServiceScopeFactory scopes, ILogger<NotificationDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await foreach (var job in queue.Channel.Reader.ReadAllAsync(stop))
        {
            try { await ProcessAsync(job, stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Notification dispatch failed for {Type}", job.Type); }
        }
    }

    private async Task ProcessAsync(NotifyRequest job, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == job.UserId && u.IsActive).Select(u => new { u.Id, u.Phone, u.PushEnabled, u.SmsEnabled }).FirstOrDefaultAsync(ct);
        if (user is null) return;

        var n = new UserNotification { UserId = user.Id, Type = job.Type, Title = job.Title, Body = job.Body, DataJson = job.Data == null ? null : JsonSerializer.Serialize(job.Data), TemplateKey = job.TemplateKey };
        db.Notifications.Add(n);
        await db.SaveChangesAsync(ct);

        var channels = new List<string> { "inapp" };
        var settings = scope.ServiceProvider.GetRequiredService<ISettings>();
        var pushOn = await settings.GetAsync<bool>("notifications.push_enabled", ct);
        var smsOn = await settings.GetAsync<bool>("notifications.sms_enabled", ct);

        if (user.PushEnabled && pushOn)
        {
            var tokens = await db.DeviceTokens.Where(t => t.UserId == user.Id).Select(t => t.Token).ToListAsync(ct);
            if (tokens.Count > 0)
            {
                var data = new Dictionary<string, string>(job.Data ?? new Dictionary<string, string>()) { ["notificationId"] = n.Id.ToString() };
                var push = scope.ServiceProvider.GetRequiredService<IPushSender>();
                try
                {
                    var invalid = await Retry(() => push.SendAsync(tokens.Select(t => new PushMessage(t, job.Title, job.Body, data)).ToList(), ct), ct);
                    channels.Add("push");
                    if (invalid.Count > 0)
                    {
                        foreach (var dead in await db.DeviceTokens.Where(t => invalid.Contains(t.Token)).ToListAsync(ct)) { dead.IsDeleted = true; dead.Token = $"removed-{dead.Id}"; }
                        await db.SaveChangesAsync(ct);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Push delivery failed for user {UserId}", user.Id); }
            }
        }

        if (job.Sms != null && user.SmsEnabled && smsOn && !string.IsNullOrWhiteSpace(user.Phone))
        {
            try { await Retry(async () => { await scope.ServiceProvider.GetRequiredService<ISmsSender>().SendAsync(user.Phone, job.Sms, ct); return 0; }, ct); channels.Add("sms"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "SMS delivery failed for user {UserId}", user.Id); }
        }

        n.Channels = string.Join(',', channels); // what was really delivered, for the admin to see
        await db.SaveChangesAsync(ct);
    }

    private static async Task<T> Retry<T>(Func<Task<T>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await work(); }
            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct); }
        }
    }
}

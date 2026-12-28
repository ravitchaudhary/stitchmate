using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;

namespace StitchMate.Infrastructure.Services;

/// <summary>
/// Sends mail through the SMTP server the admin entered under Settings > Email (read from the database, so no redeploy is needed).
/// Works with any provider: Gmail, Zoho, Outlook, SendGrid or the hosting company's own mail server.
/// </summary>
public class DbEmailSender(ISettings settings, IHostEnvironment env, ILogger<DbEmailSender> log) : IEmailSender
{
    public async Task<bool> IsConfiguredAsync(CancellationToken ct) =>
        await settings.GetAsync<bool>("email.enabled", ct)
        && !string.IsNullOrWhiteSpace(await settings.GetAsync<string>("email.smtp_host", ct))
        && !string.IsNullOrWhiteSpace(await settings.GetAsync<string>("email.from_address", ct));

    public async Task<bool> IsReadyAsync(CancellationToken ct) => await IsConfiguredAsync(ct) || env.IsDevelopment();

    public async Task<bool> RequireVerifiedAsync(CancellationToken ct) => await IsConfiguredAsync(ct) && await settings.GetAsync<bool>("email.require_verified", ct);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct)
    {
        if (!await IsConfiguredAsync(ct))
        {
            if (!env.IsDevelopment()) throw new AppException("Email is not set up yet. An admin must fill in Settings > Email.", 503);
            DevMailbox.Put(to, subject, htmlBody); // development only: nothing is sent, the mail is kept so the code can be read
            log.LogWarning("[DEV EMAIL] to {To}: {Subject}", to, subject);
            return;
        }
        var host = (await settings.GetAsync<string>("email.smtp_host", ct)).Trim();
        var port = await settings.GetAsync<int>("email.smtp_port", ct);
        var ssl = await settings.GetAsync<bool>("email.smtp_ssl", ct);
        var user = (await settings.GetAsync<string>("email.smtp_user", ct)).Trim();
        var password = await settings.GetAsync<string>("email.smtp_password", ct);
        var from = (await settings.GetAsync<string>("email.from_address", ct)).Trim();
        var fromName = await settings.GetAsync<string>("email.from_name", ct);
        try
        {
            using var msg = new MailMessage { From = new MailAddress(from, fromName), Subject = subject, Body = htmlBody, IsBodyHtml = true };
            msg.To.Add(to);
            using var client = new SmtpClient(host, port) { EnableSsl = ssl, Timeout = 20000, DeliveryMethod = SmtpDeliveryMethod.Network };
            if (user.Length > 0) client.Credentials = new NetworkCredential(user, password);
            await client.SendMailAsync(msg, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Sending email through {Host}:{Port} failed", host, port);
            throw new AppException($"The mail server did not accept the message: {ex.GetBaseException().Message}", 502);
        }
    }
}

/// <summary>The latest mail "sent" to each address while email is not set up in development, so tests can read the code.</summary>
public static class DevMailbox
{
    private static readonly ConcurrentDictionary<string, (string Subject, string Body, DateTime AtUtc)> Last = new(StringComparer.OrdinalIgnoreCase);
    public static void Put(string to, string subject, string body) => Last[to] = (subject, body, DateTime.UtcNow);
    public static (string Subject, string Body, DateTime AtUtc)? Get(string to) => Last.TryGetValue(to, out var m) ? m : null;
}

/// <summary>AES-GCM, with a key derived from the API's signing key. A stored value reads as "" if that key is ever changed.</summary>
public class AesSecretProtector : ISecretProtector
{
    private readonly byte[] _key;
    public AesSecretProtector(IOptions<JwtOptions> jwt) => _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(jwt.Value.Key), Encoding.UTF8.GetBytes("stitchmate.secrets.v1"));

    public string Protect(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length]; var tag = new byte[16];
        using (var aes = new AesGcm(_key, 16)) aes.Encrypt(nonce, data, cipher, tag);
        return "enc1:" + Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Unprotect(string stored)
    {
        if (!stored.StartsWith("enc1:")) return "";
        try
        {
            var all = Convert.FromBase64String(stored[5..]);
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch { return ""; }
    }
}

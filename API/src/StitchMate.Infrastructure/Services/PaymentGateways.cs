using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;

namespace StitchMate.Infrastructure.Services;

public class PaymentOptions
{
    /// <summary>"Razorpay" or "Mock" (development only – no money moves).</summary>
    public string Provider { get; set; } = "Mock";
    public string KeyId { get; set; } = "";
    public string KeySecret { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
}

internal static class Hmac
{
    public static string Sha256Hex(string secret, string data) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    public static bool Verify(string secret, string data, string? signature)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(signature)) return false;
        var expected = Encoding.UTF8.GetBytes(Sha256Hex(secret, data));
        var actual = Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}

public class RazorpayGateway(HttpClient http, IOptions<PaymentOptions> opts) : IPaymentGateway
{
    private readonly PaymentOptions _o = opts.Value;
    public string Provider => "Razorpay";
    public string PublicKeyId => _o.KeyId;
    public bool IsMock => false;

    private HttpRequestMessage Req(HttpMethod m, string path, object body)
    {
        var r = new HttpRequestMessage(m, path) { Content = JsonContent.Create(body) };
        r.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_o.KeyId}:{_o.KeySecret}")));
        return r;
    }

    public async Task<GatewayOrder> CreateOrderAsync(long amountMinor, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken ct)
    {
        using var res = await http.SendAsync(Req(HttpMethod.Post, "orders", new { amount = amountMinor, currency = "INR", receipt, notes }), ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new AppException("The payment provider could not start the payment. Please try again.", 502);
        return new GatewayOrder(JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!);
    }

    public bool VerifyPaymentSignature(string orderId, string paymentId, string signature) => Hmac.Verify(_o.KeySecret, $"{orderId}|{paymentId}", signature);
    public bool VerifyWebhookSignature(string rawBody, string signature) => Hmac.Verify(_o.WebhookSecret, rawBody, signature);

    public async Task<string> RefundAsync(string paymentId, long amountMinor, string reason, CancellationToken ct)
    {
        using var res = await http.SendAsync(Req(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/refund", new { amount = amountMinor, notes = new { reason } }), ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new AppException("The payment provider rejected the refund.", 502);
        return JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;
    }
}

/// <summary>Development gateway. Uses the same HMAC scheme as Razorpay so the verification path is identical. Never moves money.</summary>
public class MockGateway(IOptions<PaymentOptions> opts) : IPaymentGateway
{
    private readonly PaymentOptions _o = opts.Value;
    public string Provider => "Mock";
    public string PublicKeyId => "mock_key";
    public bool IsMock => true;
    public Task<GatewayOrder> CreateOrderAsync(long amountMinor, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken ct) => Task.FromResult(new GatewayOrder("order_mock_" + Guid.NewGuid().ToString("N")[..14]));
    public bool VerifyPaymentSignature(string orderId, string paymentId, string signature) => Hmac.Verify(_o.KeySecret, $"{orderId}|{paymentId}", signature);
    public bool VerifyWebhookSignature(string rawBody, string signature) => Hmac.Verify(_o.WebhookSecret, rawBody, signature);
    public Task<string> RefundAsync(string paymentId, long amountMinor, string reason, CancellationToken ct) => Task.FromResult("rfnd_mock_" + Guid.NewGuid().ToString("N")[..10]);
    /// <summary>Dev helper used by the mock checkout page.</summary>
    public string Sign(string orderId, string paymentId) => Hmac.Sha256Hex(_o.KeySecret, $"{orderId}|{paymentId}");
}

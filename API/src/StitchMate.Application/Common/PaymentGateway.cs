namespace StitchMate.Application.Common;

public record GatewayOrder(string Id);

/// <summary>Provider-agnostic payment gateway. Amounts are in minor units (paise). Implemented by Razorpay and a dev Mock.</summary>
public interface IPaymentGateway
{
    string Provider { get; }
    /// <summary>Publishable key id shown to the checkout page (never the secret).</summary>
    string PublicKeyId { get; }
    bool IsMock { get; }
    Task<GatewayOrder> CreateOrderAsync(long amountMinor, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken ct);
    /// <summary>Checkout callback signature: HMAC-SHA256(orderId + "|" + paymentId, keySecret).</summary>
    bool VerifyPaymentSignature(string gatewayOrderId, string gatewayPaymentId, string signature);
    /// <summary>Webhook signature: HMAC-SHA256(rawBody, webhookSecret).</summary>
    bool VerifyWebhookSignature(string rawBody, string signature);
    Task<string> RefundAsync(string gatewayPaymentId, long amountMinor, string reason, CancellationToken ct);
}

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Common;
using StitchMate.Application.Features;

namespace StitchMate.API.Controllers;

public record VerifyPaymentRequest(string GatewayPaymentId, string Signature);
public record RefundRequest(string Reason);

[Route("api/v1")]
public class PaymentsController(OrderService orders, IPaymentGateway gateway, ILogger<PaymentsController> log) : ApiBase
{
    private string BaseUrl => $"{Request.Scheme}://{Request.Host}/api/v1";

    /// <summary>Customer starts an online payment. Open <c>checkoutUrl</c> in a WebView; the order is confirmed server-side once the gateway confirms.</summary>
    [HttpPost("orders/{id:guid}/payments/initiate"), Authorize(Roles = Roles.Customer)]
    public async Task<object> Initiate(Guid id, InitiatePaymentRequest r, CancellationToken ct)
    {
        var c = await orders.InitiatePaymentAsync(id, r, ct);
        return new { c.PaymentId, c.Provider, c.KeyId, c.GatewayOrderId, c.AmountMinor, c.Currency, c.IsMock, checkoutUrl = $"{BaseUrl}/payments/{c.PaymentId}/checkout" };
    }

    [HttpGet("payments/{id:guid}/status"), Authorize(Roles = Roles.Customer)]
    public Task<PaymentStatusDto> Status(Guid id, CancellationToken ct) => orders.PaymentStatusAsync(id, ct);

    /// <summary>Hosted checkout page for WebView. The payment id is an unguessable GUID and only pending payments render.</summary>
    [HttpGet("payments/{id:guid}/checkout"), AllowAnonymous]
    public async Task<IActionResult> Checkout(Guid id, CancellationToken ct)
    {
        try
        {
            var v = await orders.CheckoutViewAsync(id, ct);
            Response.Headers.CacheControl = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            return Content(CheckoutPage.Render(v.Checkout, v.Customer, v.Email, v.Phone, v.OrderNumber, BaseUrl), "text/html");
        }
        catch (AppException ex) { return Content(CheckoutPage.Message(ex.Message), "text/html"); }
    }

    /// <summary>Checkout callback: the signature proves the gateway issued this payment id for our order.</summary>
    [HttpPost("payments/{id:guid}/verify"), AllowAnonymous, EnableRateLimiting("payments")]
    public async Task<IActionResult> Verify(Guid id, VerifyPaymentRequest r, [FromServices] IAppDbContext db, CancellationToken ct)
    {
        var orderId = await db.Payments.Where(p => p.Id == id).Select(p => p.GatewayOrderId).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Payment");
        if (!gateway.VerifyPaymentSignature(orderId, r.GatewayPaymentId, r.Signature)) { log.LogWarning("Invalid payment signature for {PaymentId}", id); throw new AppException("Invalid payment signature.", 400); }
        await orders.CompleteOnlinePaymentAsync(orderId, r.GatewayPaymentId, ct);
        return NoContent();
    }

    /// <summary>Development only (Mock provider): simulate a gateway success/failure.</summary>
    [HttpPost("payments/{id:guid}/mock-complete"), AllowAnonymous]
    public async Task<IActionResult> MockComplete(Guid id, [FromQuery] bool success, [FromServices] IAppDbContext db, [FromServices] IServiceProvider sp, CancellationToken ct)
    {
        if (!gateway.IsMock) return NotFound();
        var orderId = await db.Payments.Where(p => p.Id == id).Select(p => p.GatewayOrderId).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Payment");
        if (success) await orders.CompleteOnlinePaymentAsync(orderId, "pay_mock_" + Guid.NewGuid().ToString("N")[..12], ct);
        else await orders.FailOnlinePaymentAsync(orderId, "Simulated failure", ct);
        return NoContent();
    }

    /// <summary>Razorpay webhook – the source of truth for payment state. Signature is verified over the raw body.</summary>
    [HttpPost("payments/webhooks/razorpay"), AllowAnonymous]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        if (!gateway.VerifyWebhookSignature(body, Request.Headers["X-Razorpay-Signature"].ToString())) return Unauthorized();
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var evt = root.GetProperty("event").GetString();
            var payload = root.GetProperty("payload");
            switch (evt)
            {
                case "payment.captured":
                case "order.paid":
                {
                    var pay = payload.GetProperty("payment").GetProperty("entity");
                    await orders.CompleteOnlinePaymentAsync(pay.GetProperty("order_id").GetString()!, pay.GetProperty("id").GetString()!, ct);
                    break;
                }
                case "payment.failed":
                {
                    var pay = payload.GetProperty("payment").GetProperty("entity");
                    var reason = pay.TryGetProperty("error_description", out var d) ? d.GetString() : null;
                    await orders.FailOnlinePaymentAsync(pay.GetProperty("order_id").GetString()!, reason, ct);
                    break;
                }
            }
        }
        catch (AppException ex) when (ex.StatusCode == 404) { log.LogWarning("Webhook for unknown payment ignored"); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { log.LogWarning(ex, "Malformed webhook payload ignored"); }
        return Ok();
    }

    [HttpPost("admin/payments/{id:guid}/refund"), Permission("payments.refund")]
    public async Task<IActionResult> Refund(Guid id, RefundRequest r, CancellationToken ct) { await orders.RefundAsync(id, r.Reason, ct); return NoContent(); }
}

internal static class CheckoutPage
{
    private static string J(object o) => JsonSerializer.Serialize(o).Replace("<", "\\u003c");
    private static string E(string s) => WebUtility.HtmlEncode(s);
    private const string Style = "body{font-family:system-ui,sans-serif;background:#f6f7fb;margin:0;display:flex;min-height:100vh;align-items:center;justify-content:center}.c{background:#fff;border-radius:20px;padding:28px;max-width:360px;width:88%;text-align:center;box-shadow:0 8px 30px #0001}button{width:100%;height:50px;border:0;border-radius:12px;font-size:16px;font-weight:700;margin-top:12px;cursor:pointer}.p{background:#243f70;color:#fff}.s{background:#eef1f7;color:#243f70}";

    public static string Message(string m) => $"<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'><style>{Style}</style><div class=c><h3>{E(m)}</h3></div>";

    public static string Render(CheckoutDto c, string name, string email, string phone, string orderNumber, string baseUrl)
    {
        var amount = (c.AmountMinor / 100m).ToString("N2");
        var back = "stitchmate://payment-result";
        if (c.IsMock)
            return $@"<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'><style>{Style}</style>
<div class=c><p style='color:#a97a2c;font-weight:700;letter-spacing:1px;font-size:12px'>TEST MODE · NO REAL CHARGE</p><h2>Pay ₹{E(amount)}</h2><p>Order {E(orderNumber)}</p>
<button class=p onclick=""go(true)"">Simulate successful payment</button><button class=s onclick=""go(false)"">Simulate failure</button></div>
<script>async function go(ok){{await fetch('{baseUrl}/payments/{c.PaymentId}/mock-complete?success='+ok,{{method:'POST'}});location.href='{back}?status='+(ok?'success':'failed')+'&paymentId={c.PaymentId}'}}</script>";
        return $@"<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'><style>{Style}</style>
<div class=c><h3>Opening secure checkout…</h3><button class=s onclick=""open_()"">Open checkout</button></div>
<script src='https://checkout.razorpay.com/v1/checkout.js'></script>
<script>
var cfg={J(new { key = c.KeyId, amount = c.AmountMinor, currency = c.Currency, order_id = c.GatewayOrderId, name = "StitchMate", description = "Order " + orderNumber, prefill = new {name, email, contact = phone}, theme = new {color = "#243f70"} })};
var back='{back}', pid='{c.PaymentId}', verify='{baseUrl}/payments/'+pid+'/verify';
function done(s){{location.href=back+'?status='+s+'&paymentId='+pid}}
function open_(){{
  cfg.handler=function(r){{fetch(verify,{{method:'POST',headers:{{'Content-Type':'application/json'}},body:JSON.stringify({{gatewayPaymentId:r.razorpay_payment_id,signature:r.razorpay_signature}})}}).then(function(x){{done(x.ok?'success':'pending')}}).catch(function(){{done('pending')}})}};
  cfg.modal={{ondismiss:function(){{done('cancelled')}}}};
  var rz=new Razorpay(cfg); rz.on('payment.failed',function(){{}}); rz.open();
}}
open_();
</script>";
    }
}

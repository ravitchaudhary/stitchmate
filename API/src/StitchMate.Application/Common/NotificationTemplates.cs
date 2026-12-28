using System.Text.RegularExpressions;
using StitchMate.Domain.Common;

namespace StitchMate.Application.Common;

public record TemplateVar(string Name, string Description, string Example);
/// <param name="ProviderVars">SMS-provider variable name → placeholder it is filled from (e.g. "date" → "when").</param>
public record TemplateSms(string ProviderKey, string Text, IReadOnlyDictionary<string, string> ProviderVars);
public record TemplateDef(string Key, string Name, string Description, string Audience, NotificationType Type, string Title, string Body, TemplateVar[] Vars, TemplateSms? Sms = null);
public record ResolvedTemplate(string Title, string Body, bool Enabled, bool SmsEnabled);

/// <summary>Source of the wording actually used: an admin's customised version if there is one, otherwise the catalogue default.</summary>
public interface INotificationTemplates
{
    Task<ResolvedTemplate> ResolveAsync(string key, CancellationToken ct = default);
    void Invalidate();
}

/// <summary>
/// Every notification the platform can send. Admins may change the wording of these, but only with the placeholders each one supports,
/// and never to include amounts (push/SMS text must stay free of payment and measurement data).
/// </summary>
public static partial class TemplateCatalog
{
    private static readonly TemplateVar Order = new("order", "The order number", "SM-261124-00012");
    private static readonly TemplateVar When = new("when", "Date and time of the visit (India time)", "26 Nov, 10:30 AM IST");
    private static readonly TemplateVar Reason = new("reason", "Why it failed", "Nobody at home");
    private static readonly IReadOnlyDictionary<string, string> OrderOnly = new Dictionary<string, string> { ["order"] = "order" };

    public static readonly IReadOnlyList<TemplateDef> All =
    [
        // ---------------- customer: visits
        new("visit.scheduled.customer", "Tailor visit scheduled", "Sent to the customer when an assistant tailor is assigned.", "Customer", NotificationType.VisitUpdate,
            "Tailor visit scheduled", "Your assistant tailor will visit on {when}.", [Order, When],
            new TemplateSms("visit_scheduled", "StitchMate: Your tailor visit for order {order} is scheduled for {when}.", new Dictionary<string, string> { ["date"] = "when", ["order"] = "order" })),
        new("visit.enroute.customer", "Tailor is on the way", "Sent when the tailor sets off (only if reported promptly).", "Customer", NotificationType.VisitUpdate,
            "Your tailor is on the way", "Your assistant tailor is heading to you now.", [Order]),
        new("visit.arrived.customer", "Tailor has arrived", "Sent when the tailor arrives (only if reported promptly).", "Customer", NotificationType.VisitUpdate,
            "Your tailor has arrived", "Your assistant tailor has arrived for the visit.", [Order]),

        // ---------------- customer: measurements & fabric
        new("measurements.verified.customer", "Measurements verified", "The tailor confirmed the customer's measurements without changes.", "Customer", NotificationType.MeasurementVerified,
            "Measurements verified", "Your measurements for order {order} were verified.", [Order]),
        new("measurements.corrected.customer", "Measurements corrected", "The tailor corrected some values during the visit. Nothing is asked of the customer.", "Customer", NotificationType.MeasurementVerified,
            "Measurements corrected", "Some measurements for order {order} were corrected by our tailor during your visit. You can see them in the app.", [Order]),
        new("fabric.receipt.customer", "Fabric receipt to confirm", "The tailor recorded a fabric pickup; asks the customer to confirm.", "Customer", NotificationType.FabricReceipt,
            "Fabric receipt ready", "Please confirm in the app that you handed your fabric over for order {order}.", [Order]),

        // ---------------- customer: money
        new("quotation.ready.customer", "Amount ready to pay", "The order was placed and the amount to pay is ready.", "Customer", NotificationType.QuotationReady,
            "Your order amount is ready", "The amount for order {order} is ready. Open the app to pay; we then send our tailor to measure.", [Order],
            new TemplateSms("quotation_ready", "StitchMate: The amount for order {order} is ready. Open the app to pay.", OrderOnly)),
        new("payment.received.customer", "Payment received", "A payment was received. (Do not state amounts.)", "Customer", NotificationType.PaymentUpdate,
            "Payment received", "We received your payment for order {order}. Thank you!", [Order]),
        new("payment.refund.customer", "Refund initiated", "A refund was started.", "Customer", NotificationType.PaymentUpdate,
            "Refund initiated", "A refund for order {order} has been initiated. It can take a few days to reach your account.", [Order]),

        // ---------------- customer: order progress
        new("order.production.customer", "Production started", "Cutting has begun.", "Customer", NotificationType.OrderUpdate,
            "Production started", "We've started working on your order {order}.", [Order]),
        new("order.ready.shop", "Ready for collection (shop)", "Quality passed; the customer collects from the shop.", "Customer", NotificationType.OrderUpdate,
            "Your order is ready", "Order {order} is ready for collection at the shop.", [Order],
            new TemplateSms("order_ready", "StitchMate: Your order {order} is ready.", OrderOnly)),
        new("order.ready.home", "Ready (home delivery)", "Quality passed; the order will be delivered.", "Customer", NotificationType.OrderUpdate,
            "Your order is ready", "Order {order} is ready and will be dispatched soon.", [Order],
            new TemplateSms("order_ready", "StitchMate: Your order {order} is ready.", OrderOnly)),
        new("order.outfordelivery.customer", "Out for delivery", "The order left for delivery.", "Customer", NotificationType.OrderUpdate,
            "Out for delivery", "Order {order} is on its way to you.", [Order],
            new TemplateSms("out_for_delivery", "StitchMate: Your order {order} is out for delivery.", OrderOnly)),
        new("order.delivered.customer", "Delivered", "The order was delivered.", "Customer", NotificationType.OrderUpdate,
            "Delivered", "Order {order} was delivered. We hope you love it!", [Order]),
        new("order.onhold.customer", "Order on hold", "Staff put the order on hold.", "Customer", NotificationType.OrderUpdate,
            "Order on hold", "Order {order} is on hold. We'll be in touch shortly.", [Order]),
        new("order.cancelled.customer", "Order cancelled by the business", "Staff cancelled the order.", "Customer", NotificationType.OrderUpdate,
            "Order cancelled", "Order {order} was cancelled. Contact support if this is unexpected.", [Order]),

        // ---------------- assistant tailor
        new("visit.assigned.tailor", "New visit assigned", "Sent to the assistant tailor who gets the visit.", "Assistant tailor", NotificationType.VisitAssigned,
            "New visit assigned", "Order {order} · {when}", [Order, When]),

        new("delivery.assigned.agent", "New delivery assigned", "Sent to the delivery person who gets a parcel.", "Delivery person", NotificationType.OrderUpdate,
            "New delivery assigned", "Order {order} · {when}", [Order, When]),

        // ---------------- back office
        new("delivery.failed.office", "Delivery failed", "Tells admins and order managers a parcel could not be delivered.", "Back office", NotificationType.OrderUpdate,
            "Delivery could not be completed", "Order {order}: {reason}", [Order, Reason]),
        new("visit.failed.office", "Visit could not be completed", "Tells admins and order managers a visit failed.", "Back office", NotificationType.VisitUpdate,
            "Visit could not be completed", "Order {order}: please assign a new visit.", [Order]),
        new("visit.rescheduled.office", "Visit needs rescheduling", "Tells admins and order managers a tailor asked to reschedule.", "Back office", NotificationType.VisitUpdate,
            "Visit needs rescheduling", "Order {order}: please assign a new visit.", [Order]),
    ];

    public static TemplateDef? Find(string key) => All.FirstOrDefault(t => t.Key == key);

    [GeneratedRegex(@"\{([A-Za-z_]+)\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"₹|\bINR\b|\bRs\.?\s*\d|\bUSD\b|\$\s*\d")] private static partial Regex Amount();

    public static string Render(string text, IReadOnlyDictionary<string, string> vars) =>
        Placeholder().Replace(text, m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public static Dictionary<string, string> Examples(TemplateDef d) => d.Vars.ToDictionary(v => v.Name, v => v.Example);

    /// <summary>Returns a message if the proposed wording is not allowed, otherwise null.</summary>
    public static string? Validate(TemplateDef def, string title, string body)
    {
        title = title.Trim(); body = body.Trim();
        if (title.Length is < 3 or > 65) return "The title must be 3–65 characters (longer titles are cut off on phones).";
        if (body.Length is < 5 or > 240) return "The message must be 5–240 characters.";
        foreach (var text in new[] { title, body })
        {
            if (text.Contains('<') || text.Contains('>')) return "Use plain text only (no < or >).";
            if (Amount().IsMatch(text)) return "Do not put amounts in a notification: push and SMS text must stay free of payment details.";
            foreach (Match m in Placeholder().Matches(text))
                if (def.Vars.All(v => v.Name != m.Groups[1].Value)) return $"{{{m.Groups[1].Value}}} is not available here. You can use: {string.Join(", ", def.Vars.Select(v => "{" + v.Name + "}"))}.";
            var rest = Placeholder().Replace(text, "");
            if (rest.Contains('{') || rest.Contains('}')) return "Unmatched { or } — placeholders look like {order}.";
        }
        return null;
    }
}

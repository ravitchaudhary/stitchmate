using System.Globalization;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Common;

/// <param name="Kind">percent | int | decimal | bool | text | secret (a password: stored encrypted, never shown again)</param>
public record SettingDef(string Key, string Group, string Label, string Description, string Kind, string Default, decimal? Min = null, decimal? Max = null, string? Unit = null);

/// <summary>Every business policy an admin may change. Only settings the code actually reads are listed.</summary>
public static class SettingsCatalog
{
    public static readonly IReadOnlyList<SettingDef> All =
    [
        new("TaxPercent", "Pricing", "Tax (GST) rate", "Added to the price of every order when its amount is worked out. Orders already priced keep the rate they had.", "percent", "5", 0, 50, "%"),
        new("pricing.deposit_percent", "Pricing", "Minimum deposit", "Share of the order total the customer must pay to confirm an order. Set 0 to confirm orders at once with nothing to pay first: the whole amount is then collected by the delivery person when the order is delivered.", "percent", "50", 0, 100, "%"),


        new("fabric.company_enabled", "Fabric", "Company-supplied fabric", "When on, customers can choose fabric from your catalogue and the admin app shows Fabrics & Stock. When off, customers bring their own fabric.", "bool", "false"),

        new("visits.ontime_grace_minutes", "Field operations", "On-time arrival grace", "A tailor counts as on time if they arrive within this many minutes of the slot start (field visit report).", "int", "15", 0, 120, "min"),
        new("visits.offline_pack_max", "Field operations", "Offline visits per download", "Maximum open visits an Assistant Tailor's phone downloads for offline work.", "int", "30", 5, 100, "visits"),

        new("orders.ageing_warn_days", "Orders", "Order ageing: warning", "Open orders older than this are highlighted as slow in the ageing report.", "int", "14", 3, 120, "days"),
        new("orders.ageing_critical_days", "Orders", "Order ageing: critical", "Open orders older than this are flagged as critical in the ageing report.", "int", "30", 5, 365, "days"),

        new("notifications.push_enabled", "Notifications", "Push notifications", "Master switch. Turn off to stop all push messages (the in-app inbox still works).", "bool", "true"),
        new("email.enabled", "Email", "Send emails", "Turn on once the mail server below is filled in. Verification codes and forgotten-password codes are emailed to customers from this server.", "bool", "false"),
        new("email.smtp_host", "Email", "Mail server (SMTP host)", "For example smtp.gmail.com, smtp.zoho.in or mail.yourdomain.com. Your email provider or hosting company gives you this.", "text", ""),
        new("email.smtp_port", "Email", "Mail server port", "Usually 587 (with SSL/TLS on) or 465. Use the port your provider tells you.", "int", "587", 1, 65535),
        new("email.smtp_ssl", "Email", "Use SSL / TLS", "Keep on unless your mail server is on the same machine and does not support it.", "bool", "true"),
        new("email.smtp_user", "Email", "Mail account (user name)", "Usually the full email address of the sending account. Leave blank if the server needs no sign-in.", "text", ""),
        new("email.smtp_password", "Email", "Mail account password", "Gmail and many others need an app password, not the normal one. It is stored encrypted and is never shown again; leave it as it is to keep the saved one.", "secret", ""),
        new("email.from_address", "Email", "Sender email address", "The address customers see the code come from, e.g. noreply@yourdomain.com. Some providers only allow the account's own address.", "text", ""),
        new("email.from_name", "Email", "Sender name", "The name shown next to the sender address.", "text", "StitchMate"),
        new("email.require_verified", "Email", "Customers must verify their email", "When on (and Send emails is on), a new customer has to enter the code emailed to them before placing an order.", "bool", "true"),

        new("notifications.sms_enabled", "Notifications", "SMS notifications", "Master switch for milestone SMS. Security codes (OTP) are always sent.", "bool", "true"),
    ];

    /// <summary>What the admin app shows (and sends back unchanged) for a password that is already saved.</summary>
    public const string SecretMask = "********";

    public static SettingDef? Find(string key) => All.FirstOrDefault(d => d.Key == key);
    public static string DefaultOf(string key) => Find(key)?.Default ?? "";

    /// <summary>Returns an error message if the value is invalid for this setting, otherwise null.</summary>
    public static string? Validate(SettingDef d, string value)
    {
        switch (d.Kind)
        {
            case "bool": return value is "true" or "false" ? null : $"{d.Label} must be on or off.";
            case "int":
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return $"{d.Label} must be a whole number.";
                return Range(d, i);
            case "percent" or "decimal":
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var m)) return $"{d.Label} must be a number.";
                return decimal.Round(m, 2) != m ? $"{d.Label} can have at most 2 decimal places." : Range(d, m);
            default: return value.Length > 200 ? $"{d.Label} is too long." : null;
        }
    }

    private static string? Range(SettingDef d, decimal v) =>
        (d.Min != null && v < d.Min) || (d.Max != null && v > d.Max) ? $"{d.Label} must be between {d.Min} and {d.Max}." : null;
}

/// <summary>Typed, cached access to the admin-managed settings. Falls back to the catalogue default if a value is missing or invalid.</summary>
/// <summary>Encrypts secrets (such as the mail password) before they are stored in the database.</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    /// <summary>Returns "" if the value cannot be read (e.g. the signing key changed): the admin simply enters it again.</summary>
    string Unprotect(string stored);
}

public interface ISettings
{
    Task<T> GetAsync<T>(string key, CancellationToken ct = default);
    /// <summary>Drops the cache so a change is visible immediately on this instance.</summary>
    void Invalidate();
}

/// <summary>Computes and checks a keyed hash over an audit entry so edits made outside the application are detectable.</summary>
public interface IAuditSealer
{
    string? Seal(AuditLog entry);
    bool Verify(AuditLog entry);
}

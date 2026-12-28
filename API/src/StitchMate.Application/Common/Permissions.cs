using StitchMate.Domain.Common;

namespace StitchMate.Application.Common;

/// <param name="Needs">Permissions that must also be granted for this one to be usable (e.g. you cannot quote an order you cannot open).</param>
/// <param name="AdminOnly">Never grantable to anyone but Admin (privilege-escalation guard).</param>
public record PermissionDef(string Key, string Module, string Name, string Description, UserRole[] Defaults, string[]? Needs = null, bool Sensitive = false, bool AdminOnly = false);

public record RoleDef(UserRole Role, string Name, string Description, string Kind);

/// <summary>
/// The single list of things a back-office user can be allowed to do. Endpoints are protected by these keys,
/// the role-to-permission matrix is stored in the database, and the defaults below reproduce the original behaviour.
/// </summary>
public static class PermissionCatalog
{
    private const UserRole O = UserRole.OrderManager, S = UserRole.Supervisor, I = UserRole.InventoryStaff, P = UserRole.ProductionTailor, Q = UserRole.QualityChecker;
    private static readonly UserRole[] None = [];

    public static readonly PermissionDef[] All =
    [
        new("dashboard.view", "Dashboard", "View the dashboard", "Order and visit totals on the home page.", [O, S]),

        new("orders.view", "Orders", "View orders", "Search and open orders, payments and handovers.", [O, S, I, P, Q]),
        new("orders.quote", "Orders", "See order prices and payments", "See order totals, balances and the money columns on the order board.", [O], ["orders.view"]),
        new("orders.payment", "Orders", "Record payments", "Record cash, UPI or bank payments received at the shop.", [O], ["orders.view"], Sensitive: true),
        new("orders.status", "Orders", "Change order status", "Move an order forward (confirm, hold, ready, deliver).", [O], ["orders.view"]),
        new("orders.cancel", "Orders", "Cancel orders", "Cancel an order on a customer's behalf.", [O], ["orders.view"], Sensitive: true),
        new("orders.notes", "Orders", "Add order notes", "Leave private staff notes on an order.", [O, S, I, P, Q], ["orders.view"]),
        new("orders.export", "Orders", "Export orders", "Download the filtered order list as a spreadsheet.", None, ["orders.view"], Sensitive: true),
        new("orders.override", "Orders", "Approve verification exceptions", "Let an order enter production without verified measurements.", None, ["orders.view"], Sensitive: true),
        new("payments.refund", "Orders", "Refund payments", "Return money to the customer.", None, ["orders.view"], Sensitive: true),

        new("visits.view", "Field visits", "View visits and tailors", "The visit board, tailor availability and service areas.", [O, S]),
        new("visits.assign", "Field visits", "Assign visits", "Schedule a visit and choose the assistant tailor.", [O], ["visits.view"]),

        new("measurements.review", "Measurements", "View measurement history", "Measurement versions and their change history.", [O, S]),
        new("measurements.correct", "Measurements", "Correct measurements", "Create a corrected measurement version.", [S], ["measurements.review"], Sensitive: true),

        new("production.view", "Production", "View production tasks", "The production board and task measurements.", [O, S, P, Q]),
        new("production.assign", "Production", "Assign production tasks", "Give a garment to a production tailor.", [O, S], ["production.view"]),
        new("production.advance", "Production", "Progress production tasks", "Mark cutting, stitching and finishing steps done.", [O, S, P], ["production.view"]),
        new("quality.inspect", "Production", "Quality checks", "See the QC queue and record pass or fail.", [S, Q], ["production.view"]),

        new("catalog.view", "Catalogue", "View catalogue", "Garments, categories, design options and the measurement master.", [O, S]),
        new("catalog.manage", "Catalogue", "Edit catalogue and prices", "Create and change garments, prices, design options and measurement fields.", None, ["catalog.view"], Sensitive: true),
        new("rules.view", "Catalogue", "View consumption rules", "Fabric consumption rules and the estimate tester.", [O, S]),
        new("rules.manage", "Catalogue", "Edit consumption rules", "Create and change fabric consumption rules.", None, ["rules.view"], Sensitive: true),

        new("fabric.view", "Fabric & stock", "View fabric and stock", "Stock levels, reservations and stock history.", [O, S, I]),
        new("fabric.manage", "Fabric & stock", "Manage fabric and stock", "Edit fabric prices, adjust stock and inspect received fabric.", [I], ["fabric.view"], Sensitive: true),

        new("deliveries.view", "Deliveries", "View deliveries", "Ready orders and the delivery board.", [O, S]),
        new("deliveries.assign", "Deliveries", "Assign deliveries", "Send ready orders out with a delivery person, read the handover code and cancel deliveries.", [O], ["deliveries.view"]),

        new("customers.view", "Customers", "View customers", "Find customers and open their profile, addresses, orders and notes. Opening a profile is recorded.", [O, S]),
        new("customers.manage", "Customers", "Manage customers", "Correct contact details, disable or re-enable an account, sign a customer out and keep staff notes.", [O], ["customers.view"], Sensitive: true),
        new("customers.export", "Customers", "Export customer data", "Download the customer list, or one customer's personal data for an access request.", None, ["customers.view"], Sensitive: true),

        new("analytics.view", "Reports", "View analytics", "Trends, funnel, cycle times and customer and product mix. Money figures also need the sales & collections permission.", [O, S]),
        new("reports.view", "Reports", "Operational reports", "Ageing, delivery, field visits, workload, measurement quality and fabric variance.", [O, S]),
        new("reports.finance", "Reports", "Sales & collections report", "Booked value, cash collected, refunds and balances.", [O], null, Sensitive: true),
        new("reports.production", "Reports", "Production & quality report", "Throughput, cycle time and defects.", [O, S, Q]),
        new("reports.inventory", "Reports", "Fabric inventory report", "Stock value, reorder status and days of cover.", [O, S, I]),

        new("areas.manage", "Administration", "Manage service areas", "Create and change the areas you serve.", None),
        new("banners.manage", "Administration", "Manage banners", "Put offers, festival greetings and notices in front of customers, tailors, delivery staff and admin users for a set time.", None),
        new("audit.view", "Administration", "View the audit log", "Who changed what, including sign-in events.", None, null, Sensitive: true),
        new("settings.manage", "Administration", "Change settings", "Business policies, deposit %, thresholds and the storage health check.", None, null, Sensitive: true),
        new("templates.manage", "Administration", "Edit notification templates", "Change the wording of customer and staff notifications.", None),
        new("staff.manage", "Administration", "Manage staff accounts", "Create staff, reset passwords, sign people out.", None, null, Sensitive: true, AdminOnly: true),
        new("roles.manage", "Administration", "Manage roles and permissions", "Change what each role can do and move people between roles.", None, null, Sensitive: true, AdminOnly: true),
    ];

    public static readonly RoleDef[] Roles =
    [
        new(UserRole.Admin, "Admin", "Owner of the business. Always has every permission; this cannot be reduced, so you can never lock yourself out.", "admin"),
        new(UserRole.OrderManager, "Order manager", "Runs day-to-day orders: quotations, payments, visit scheduling and production hand-off.", "configurable"),
        new(UserRole.Supervisor, "Supervisor", "Reviews and corrects measurements, oversees production and quality.", "configurable"),
        new(UserRole.InventoryStaff, "Inventory staff", "Looks after fabric stock and receives fabric from customers.", "configurable"),
        new(UserRole.ProductionTailor, "Production tailor", "Works the stitching floor on the garments assigned to them.", "configurable"),
        new(UserRole.QualityChecker, "Quality checker", "Inspects finished garments and records pass or fail.", "configurable"),
        new(UserRole.DeliveryAgent, "Delivery person", "Uses the Delivery mobile app. Sees only the parcels assigned to them; not part of this matrix.", "fixed"),
        new(UserRole.AssistantTailor, "Assistant tailor", "Field staff using the mobile app. Access is fixed to their own assigned visits and is not part of this matrix.", "fixed"),
    ];

    private static readonly Dictionary<string, PermissionDef> Index = All.ToDictionary(p => p.Key);
    public static PermissionDef? Find(string key) => Index.GetValueOrDefault(key);
    public static bool IsConfigurable(UserRole r) => Roles.Any(x => x.Role == r && x.Kind == "configurable");
    public static IEnumerable<string> Defaults(UserRole r) => r == UserRole.Admin ? All.Select(p => p.Key) : All.Where(p => p.Defaults.Contains(r)).Select(p => p.Key);

    /// <summary>Returns a message if the set is not allowed, otherwise null.</summary>
    public static string? Validate(UserRole role, IReadOnlyCollection<string> grants)
    {
        if (!IsConfigurable(role)) return "This role's permissions cannot be changed.";
        foreach (var g in grants)
        {
            var d = Find(g);
            if (d == null) return $"Unknown permission '{g}'.";
            if (d.AdminOnly) return $"'{d.Name}' can only be held by Admin.";
            foreach (var n in d.Needs ?? []) if (!grants.Contains(n)) return $"'{d.Name}' also needs '{Find(n)!.Name}'.";
        }
        return null;
    }
}

public interface IPermissionService
{
    /// <summary>Effective permissions of a role (defaults plus the admin's changes). Admin always has all.</summary>
    Task<HashSet<string>> ForRoleAsync(UserRole role, CancellationToken ct = default);
    /// <summary>The person's current role and status from the database (briefly cached), so demotions and deactivations apply at once rather than when the access token expires.</summary>
    Task<(UserRole Role, bool Active)?> LiveUserAsync(Guid userId, CancellationToken ct = default);
    void InvalidateRoles();
    void InvalidateUser(Guid userId);
}

using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record ReportInfo(string Key, string Title, string Group, string Description, bool UsesRange);
/// <param name="Format">money | number | percent | days | hours | meters</param>
/// <param name="Tone">neutral | good | warn | bad</param>
public record ReportKpi(string Label, double Value, string Format, string? Hint = null, string Tone = "neutral");
/// <param name="Kind">bar | stacked | line | area</param>
public record ReportChart(string Key, string Title, string Kind, string XKey, string[] Series, string[] SeriesLabels, string Format, List<Dictionary<string, object?>> Points);
/// <param name="Formats">per column: text | int | number | money | percent | days | hours | meters | date | datetime</param>
public record ReportTable(string Key, string Title, string[] Columns, string[] Formats, List<object?[]> Rows);
public record ReportResult(string Key, string Title, DateTime? FromUtc, DateTime? ToUtc, DateTime GeneratedAtUtc, List<ReportKpi> Kpis, List<ReportChart> Charts, List<ReportTable> Tables, List<string> Notes);

/// <summary>
/// Operational and financial reports for the admin app. Day boundaries follow India Standard Time (the business's local day),
/// ranges are capped at one year, and every report is authorised per role on the server.
/// </summary>
public class ReportService(IAppDbContext db, ICurrentUser user, ISettings settings, IPermissionService perms)
{
    private const int IstMinutes = 330;

    private static readonly (ReportInfo Info, string Permission)[] Catalog =
    [
        (new("sales", "Sales & collections", "Finance", "Booked value, cash collected, refunds and outstanding balances.", true), "reports.finance"),
        (new("ageing", "Order ageing", "Orders", "Open orders by age and status, with the oldest still in flight.", false), "reports.view"),
        (new("delivery", "On-time delivery", "Orders", "Orders ready against the promised lead time of their garments.", true), "reports.view"),
        (new("production", "Production & quality", "Production", "Throughput, cycle time, first-pass quality and defects.", true), "reports.production"),
        (new("fabric-variance", "Fabric estimate vs actual", "Fabric", "How far the consumption rules are from what cutting really used.", true), "reports.view"),
        (new("inventory", "Fabric inventory", "Fabric", "Stock, reservations, value, reorder status and days of cover.", true), "reports.inventory"),
        (new("visits", "Field visit performance", "Field operations", "Completion, punctuality and duration per assistant tailor.", true), "reports.view"),
        (new("workload", "Tailor workload (next 7 days)", "Field operations", "Scheduled visits against each tailor's daily capacity.", false), "reports.view"),
        (new("measurement-quality", "Measurement quality", "Quality", "Which measurements customers get wrong, and how fast verification happens.", true), "reports.view"),
    ];

    public async Task<List<ReportInfo>> ListAsync(CancellationToken ct)
    {
        var mine = await MineAsync(ct);
        var stock = await settings.GetAsync<bool>("fabric.company_enabled", ct);
        return Catalog.Where(c => mine.Contains(c.Permission) && (stock || c.Info.Key != "inventory")).Select(c => c.Info).ToList();
    }

    private async Task<HashSet<string>> MineAsync(CancellationToken ct)
    {
        var live = user.UserId is { } id ? await perms.LiveUserAsync(id, ct) : null;
        return live is { Active: true } l ? await perms.ForRoleAsync(l.Role, ct) : [];
    }

    private record Range(DateTime Start, DateTime End, DateTime From, DateTime To, int Days);

    private static Range ParseRange(DateTime? from, DateTime? to)
    {
        var t = (to ?? ToIst(DateTime.UtcNow)).Date;
        var f = (from ?? t.AddDays(-29)).Date;
        if (f > t) throw new AppException("The start date must be on or before the end date.");
        if ((t - f).TotalDays > 366) throw new AppException("Choose a range of at most one year.");
        var start = DateTime.SpecifyKind(f, DateTimeKind.Utc).AddMinutes(-IstMinutes);
        var end = DateTime.SpecifyKind(t.AddDays(1), DateTimeKind.Utc).AddMinutes(-IstMinutes);
        return new Range(start, end, f, t, (int)(t - f).TotalDays + 1);
    }

    private static DateTime ToIst(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddMinutes(IstMinutes);
    private static string Day(DateTime utc) => ToIst(utc).ToString("yyyy-MM-dd");
    private static IEnumerable<string> Days(Range r) => Enumerable.Range(0, r.Days).Select(i => r.From.AddDays(i).ToString("yyyy-MM-dd"));
    private static double Pct(double part, double whole) => whole <= 0 ? 0 : Math.Round(part / whole * 100, 1);
    private static double Avg(IEnumerable<double> v) { var l = v.ToList(); return l.Count == 0 ? 0 : Math.Round(l.Average(), 1); }
    private static string Human(string s) => System.Text.RegularExpressions.Regex.Replace(s, "([a-z])([A-Z])", "$1 $2");
    private static Dictionary<string, object?> P(params (string, object?)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);
    private static ReportTable T(string key, string title, string[] cols, string[] fmt, IEnumerable<object?[]> rows) => new(key, title, cols, fmt, rows.ToList());

    public async Task<ReportResult> RunAsync(string key, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var def = Catalog.FirstOrDefault(c => c.Info.Key == key);
        if (def.Info is null) throw AppException.NotFound("Report");
        if (!(await MineAsync(ct)).Contains(def.Permission)) throw AppException.Forbidden("You do not have access to this report.");
        if (key == "inventory" && !await settings.GetAsync<bool>("fabric.company_enabled", ct)) throw AppException.NotFound("Report");
        var r = def.Info.UsesRange ? ParseRange(from, to) : ParseRange(null, null);
        var res = key switch
        {
            "sales" => await Sales(r, ct),
            "ageing" => await Ageing(ct),
            "delivery" => await Delivery(r, ct),
            "production" => await Production(r, ct),
            "fabric-variance" => await FabricVariance(r, ct),
            "inventory" => await Inventory(r, ct),
            "visits" => await Visits(r, ct),
            "workload" => await Workload(ct),
            "measurement-quality" => await MeasurementQuality(r, ct),
            _ => throw AppException.NotFound("Report"),
        };
        return res with { Title = def.Info.Title, FromUtc = def.Info.UsesRange ? r.Start : null, ToUtc = def.Info.UsesRange ? r.End : null, GeneratedAtUtc = DateTime.UtcNow };
    }

    private static ReportResult Make(string key, List<ReportKpi> k, List<ReportChart> c, List<ReportTable> t, params string[] notes) => new(key, "", null, null, DateTime.UtcNow, k, c, t, notes.ToList());

    // ============================================================ Sales
    private async Task<ReportResult> Sales(Range r, CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking().Where(o => o.ConfirmedAtUtc >= r.Start && o.ConfirmedAtUtc < r.End)
            .Select(o => new { o.Id, o.Status, o.TotalAmount, o.ConfirmedAtUtc, o.FabricSource }).ToListAsync(ct);
        var booked = orders.Where(o => o.Status != OrderStatus.Cancelled).ToList();
        var ids = booked.Select(o => o.Id).ToList();
        var items = await db.OrderItems.AsNoTracking().Where(i => ids.Contains(i.OrderId)).Select(i => new { i.OrderId, GarmentName = i.Garment!.Name, i.Quantity, i.LineTotal }).ToListAsync(ct);
        var pays = await db.Payments.AsNoTracking().Where(p => p.CompletedAtUtc >= r.Start && p.CompletedAtUtc < r.End && (p.Status == PaymentStatus.Succeeded || p.Status == PaymentStatus.Refunded))
            .Select(p => new { p.Amount, p.Method, p.Status, p.CompletedAtUtc }).ToListAsync(ct);
        var ok = pays.Where(p => p.Status == PaymentStatus.Succeeded).ToList();
        var refunded = pays.Where(p => p.Status == PaymentStatus.Refunded).Sum(p => p.Amount);
        var outstanding = await db.Orders.AsNoTracking().Where(o => o.ConfirmedAtUtc != null && o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled).SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid), ct) ?? 0;
        var bookedValue = booked.Sum(o => o.TotalAmount);

        var kpis = new List<ReportKpi>
        {
            new("Orders booked", booked.Count, "number", cancelledHint(orders.Count - booked.Count)),
            new("Booked value", (double)bookedValue, "money", "Total of confirmed orders", "good"),
            new("Average order value", booked.Count == 0 ? 0 : (double)Math.Round(bookedValue / booked.Count), "money"),
            new("Cash collected", (double)ok.Sum(p => p.Amount), "money", "Successful payments received in the period", "good"),
            new("Refunded", (double)refunded, "money", "Payments received in the period that were later refunded", refunded > 0 ? "warn" : "neutral"),
            new("Outstanding balance", (double)outstanding, "money", "Still to collect on open orders (all time)", outstanding > 0 ? "warn" : "neutral"),
        };
        static string? cancelledHint(int n) => n > 0 ? $"{n} cancelled after confirmation" : null;

        var bookedByDay = booked.GroupBy(o => Day(o.ConfirmedAtUtc!.Value)).ToDictionary(g => g.Key, g => g.Sum(o => o.TotalAmount));
        var paidByDay = ok.GroupBy(p => Day(p.CompletedAtUtc!.Value)).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        var points = Days(r).Select(d => P(("day", d), ("booked", bookedByDay.GetValueOrDefault(d)), ("collected", paidByDay.GetValueOrDefault(d)))).ToList();

        var byGarment = items.GroupBy(i => i.GarmentName).Select(g => new { Name = g.Key, Qty = g.Sum(x => x.Quantity), Rev = g.Sum(x => x.LineTotal) }).OrderByDescending(x => x.Rev).ToList();
        var byMethod = ok.GroupBy(p => p.Method).Select(g => new { M = g.Key, N = g.Count(), A = g.Sum(p => p.Amount) }).OrderByDescending(x => x.A);
        var bySource = booked.GroupBy(o => o.FabricSource).Select(g => new { S = g.Key, N = g.Count(), V = g.Sum(o => o.TotalAmount) });

        return Make("sales", kpis,
            [new("daily", "Booked value and cash collected by day", "bar", "day", ["booked", "collected"], ["Booked", "Collected"], "money", points)],
            [
                T("garments", "Revenue by garment", ["Garment", "Units", "Revenue", "Share"], ["text", "int", "money", "percent"], byGarment.Select(g => new object?[] { g.Name, g.Qty, g.Rev, Pct((double)g.Rev, (double)byGarment.Sum(x => x.Rev)) })),
                T("methods", "Collections by payment method", ["Method", "Payments", "Amount"], ["text", "int", "money"], byMethod.Select(m => new object?[] { m.M.ToString(), m.N, m.A })),
                T("source", "Orders by fabric source", ["Fabric source", "Orders", "Booked value"], ["text", "int", "money"], bySource.Select(s => new object?[] { Human(s.S.ToString()), s.N, s.V })),
            ],
            "Booked value counts orders by the day they were confirmed (deposit paid). Cash collected counts payments by the day they succeeded.");
    }

    // ============================================================ Ageing
    private async Task<ReportResult> Ageing(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var open = await db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.OrderNumber, Customer = o.Customer!.User!.FullName, o.Status, o.CreatedAtUtc, o.TotalAmount, o.AmountPaid }).ToListAsync(ct);
        var rows = open.Select(o => new { o.OrderNumber, o.Customer, o.Status, o.CreatedAtUtc, o.TotalAmount, o.AmountPaid, Age = Math.Round((now - o.CreatedAtUtc).TotalDays, 1) }).ToList();
        string[] buckets = ["0–3 days", "4–7 days", "8–14 days", "15–30 days", "30+ days"];
        int Bucket(double age) => age <= 3 ? 0 : age <= 7 ? 1 : age <= 14 ? 2 : age <= 30 ? 3 : 4;
        var counts = new int[5]; foreach (var x in rows) counts[Bucket(x.Age)]++;
        var points = buckets.Select((b, i) => P(("bucket", b), ("orders", counts[i]))).ToList();

        var warn = await settings.GetAsync<int>("orders.ageing_warn_days", ct);
        var crit = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        var kpis = new List<ReportKpi>
        {
            new("Open orders", rows.Count, "number"),
            new("Average age", Avg(rows.Select(x => x.Age)), "days"),
            new("Oldest open order", rows.Count == 0 ? 0 : rows.Max(x => x.Age), "days", rows.OrderByDescending(x => x.Age).FirstOrDefault()?.OrderNumber, rows.Any(x => x.Age > crit) ? "bad" : "neutral"),
            new($"Older than {warn} days", rows.Count(x => x.Age > warn), "number", null, rows.Any(x => x.Age > warn) ? "warn" : "good"),
        };
        return Make("ageing", kpis,
            [new("buckets", "Open orders by age", "bar", "bucket", ["orders"], ["Orders"], "number", points)],
            [
                T("status", "By status", ["Status", "Orders", "Average age (days)", "Oldest (days)"], ["text", "int", "days", "days"],
                    rows.GroupBy(x => x.Status).OrderBy(g => g.Key).Select(g => new object?[] { Human(g.Key.ToString()), g.Count(), Avg(g.Select(x => x.Age)), g.Max(x => x.Age) })),
                T("oldest", "Oldest open orders", ["Order", "Customer", "Status", "Age (days)", "Created", "Total", "Paid"], ["text", "text", "text", "days", "date", "money", "money"],
                    rows.OrderByDescending(x => x.Age).Take(25).Select(x => new object?[] { x.OrderNumber, x.Customer, Human(x.Status.ToString()), x.Age, x.CreatedAtUtc, x.TotalAmount, x.AmountPaid })),
            ],
            "A snapshot of today; it is not affected by the date range. Age is counted from the day the customer placed the order.");
    }

    // ============================================================ On-time delivery
    private async Task<ReportResult> Delivery(Range r, CancellationToken ct)
    {
        var events = await db.OrderStatusHistory.AsNoTracking().Where(h => h.Status == OrderStatus.ReadyForCollection && h.CreatedAtUtc >= r.Start && h.CreatedAtUtc < r.End)
            .Select(h => new { h.OrderId, h.CreatedAtUtc }).ToListAsync(ct);
        var ready = events.GroupBy(e => e.OrderId).ToDictionary(g => g.Key, g => g.Min(e => e.CreatedAtUtc));
        var ids = ready.Keys.ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => ids.Contains(o.Id) && o.ConfirmedAtUtc != null)
            .Select(o => new { o.Id, o.OrderNumber, Customer = o.Customer!.User!.FullName, o.ConfirmedAtUtc, o.FulfilmentType, Days = o.Items.Select(i => (int?)i.Garment!.EstimatedDays).Max() }).ToListAsync(ct);
        var rows = orders.Select(o =>
        {
            var due = o.ConfirmedAtUtc!.Value.AddDays(o.Days ?? 7);
            var at = ready[o.Id];
            return new { o.OrderNumber, o.Customer, o.FulfilmentType, Confirmed = o.ConfirmedAtUtc!.Value, Due = due, Ready = at, Lead = (at - o.ConfirmedAtUtc!.Value).TotalDays, Late = Math.Max(0, (at - due).TotalDays), OnTime = at <= due };
        }).ToList();
        var late = rows.Where(x => !x.OnTime).ToList();

        var kpis = new List<ReportKpi>
        {
            new("Orders ready", rows.Count, "number"),
            new("On-time rate", Pct(rows.Count(x => x.OnTime), rows.Count), "percent", $"{rows.Count(x => x.OnTime)} of {rows.Count}", rows.Count == 0 ? "neutral" : Pct(rows.Count(x => x.OnTime), rows.Count) >= 90 ? "good" : Pct(rows.Count(x => x.OnTime), rows.Count) >= 75 ? "warn" : "bad"),
            new("Average lead time", Avg(rows.Select(x => x.Lead)), "days", "Confirmation to ready"),
            new("Average days late", Avg(late.Select(x => x.Late)), "days", $"{late.Count} late orders", late.Count > 0 ? "warn" : "good"),
        };
        string Week(DateTime d) { var i = ToIst(d).Date; return i.AddDays(-(((int)i.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd"); }
        var weekly = rows.GroupBy(x => Week(x.Ready)).OrderBy(g => g.Key).Select(g => P(("week", g.Key), ("onTime", g.Count(x => x.OnTime)), ("late", g.Count(x => !x.OnTime)))).ToList();

        return Make("delivery", kpis,
            [new("weekly", "Ready orders per week (week starting Monday)", "stacked", "week", ["onTime", "late"], ["On time", "Late"], "number", weekly)],
            [
                T("service", "By service type", ["Service", "Orders", "On-time rate"], ["text", "int", "percent"], rows.GroupBy(x => x.FulfilmentType).Select(g => new object?[] { Human(g.Key.ToString()), g.Count(), Pct(g.Count(x => x.OnTime), g.Count()) })),
                T("late", "Late orders", ["Order", "Customer", "Promised by", "Ready", "Days late"], ["text", "text", "date", "date", "days"], late.OrderByDescending(x => x.Late).Take(50).Select(x => new object?[] { x.OrderNumber, x.Customer, x.Due, x.Ready, Math.Round(x.Late, 1) })),
            ],
            "Promised date = confirmation date + the longest estimated days among the order's garments (set on each garment). 'Ready' is when the order first passed quality and became ready for collection or dispatch.");
    }

    // ============================================================ Production & quality
    private async Task<ReportResult> Production(Range r, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var done = await db.ProductionTasks.AsNoTracking().Where(t => t.CompletedAtUtc >= r.Start && t.CompletedAtUtc < r.End)
            .Select(t => new { t.Id, Garment = t.OrderItem!.Garment!.Name, t.ProductionTailorId, t.StartedAtUtc, t.CompletedAtUtc }).ToListAsync(ct);
        var checks = await db.QualityChecks.AsNoTracking().Where(q => q.CreatedAtUtc >= r.Start && q.CreatedAtUtc < r.End)
            .Select(q => new { q.ProductionTaskId, q.Passed, q.DefectNotes, q.CreatedAtUtc, Garment = db.ProductionTasks.Where(t => t.Id == q.ProductionTaskId).Select(t => t.OrderItem!.Garment!.Name).FirstOrDefault() }).ToListAsync(ct);
        var wip = await db.ProductionTasks.AsNoTracking().Where(t => t.Stage != ProductionStage.Completed).Select(t => new { t.Stage, t.DueDateUtc }).ToListAsync(ct);
        var tailors = await db.Users.AsNoTracking().Where(u => u.Role == UserRole.ProductionTailor).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var cycle = done.Where(t => t.StartedAtUtc != null).Select(t => (t.CompletedAtUtc!.Value - t.StartedAtUtc!.Value).TotalDays).ToList();
        var firstChecks = checks.GroupBy(c => c.ProductionTaskId).Select(g => g.OrderBy(c => c.CreatedAtUtc).First()).ToList();
        var fpy = Pct(firstChecks.Count(c => c.Passed), firstChecks.Count);
        var failedChecks = checks.Count(c => !c.Passed);
        var overdue = wip.Count(w => w.DueDateUtc != null && w.DueDateUtc < now);

        var kpis = new List<ReportKpi>
        {
            new("Garments completed", done.Count, "number"),
            new("Average cycle time", Avg(cycle), "days", "Cutting start to finished"),
            new("First-pass quality", fpy, "percent", $"{firstChecks.Count(c => c.Passed)} of {firstChecks.Count} passed first time", firstChecks.Count == 0 ? "neutral" : fpy >= 90 ? "good" : fpy >= 75 ? "warn" : "bad"),
            new("Failed inspections", failedChecks, "number", "Sent back for rework", failedChecks > 0 ? "warn" : "good"),
            new("In production now", wip.Count, "number", overdue > 0 ? $"{overdue} past their due date" : null, overdue > 0 ? "warn" : "neutral"),
        };
        var perDay = done.GroupBy(t => Day(t.CompletedAtUtc!.Value)).ToDictionary(g => g.Key, g => g.Count());
        var points = Days(r).Select(d => P(("day", d), ("completed", perDay.GetValueOrDefault(d)))).ToList();

        return Make("production", kpis,
            [new("daily", "Garments completed per day", "bar", "day", ["completed"], ["Completed"], "number", points)],
            [
                T("garments", "By garment", ["Garment", "Completed", "Avg cycle (days)", "Inspections", "Pass rate"], ["text", "int", "days", "int", "percent"],
                    done.GroupBy(t => t.Garment).OrderByDescending(g => g.Count()).Select(g => { var c = checks.Where(x => x.Garment == g.Key).ToList(); return new object?[] { g.Key, g.Count(), Avg(g.Where(t => t.StartedAtUtc != null).Select(t => (t.CompletedAtUtc!.Value - t.StartedAtUtc!.Value).TotalDays)), c.Count, Pct(c.Count(x => x.Passed), c.Count) }; })),
                T("tailors", "By production tailor", ["Tailor", "Completed", "Avg cycle (days)"], ["text", "int", "days"],
                    done.GroupBy(t => t.ProductionTailorId).OrderByDescending(g => g.Count()).Select(g => new object?[] { tailors.GetValueOrDefault(g.Key, "—"), g.Count(), Avg(g.Where(t => t.StartedAtUtc != null).Select(t => (t.CompletedAtUtc!.Value - t.StartedAtUtc!.Value).TotalDays)) })),
                T("defects", "Most common defects", ["Defect (as noted)", "Times"], ["text", "int"],
                    checks.Where(c => !c.Passed && !string.IsNullOrWhiteSpace(c.DefectNotes)).GroupBy(c => c.DefectNotes!.Trim().ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(15).Select(g => new object?[] { g.Key, g.Count() })),
                T("wip", "Work in progress by stage", ["Stage", "Garments", "Past due"], ["text", "int", "int"],
                    wip.GroupBy(w => w.Stage).OrderBy(g => g.Key).Select(g => new object?[] { Human(g.Key.ToString()), g.Count(), g.Count(w => w.DueDateUtc != null && w.DueDateUtc < now) })),
            ],
            "Cycle time runs from the start of cutting to the end of finishing. First-pass quality looks at each garment's first inspection in the period. Work in progress is a snapshot of today.");
    }

    // ============================================================ Fabric estimate vs actual
    private async Task<ReportResult> FabricVariance(Range r, CancellationToken ct)
    {
        var rows = await db.ProductionTasks.AsNoTracking().Where(t => t.ActualFabricMeters != null && t.ActualRecordedAtUtc >= r.Start && t.ActualRecordedAtUtc < r.End)
            .Select(t => new { t.Id, ItemId = t.OrderItem!.Id, Order = t.OrderItem.Order!.OrderNumber, Garment = t.OrderItem.Garment!.Name, Est = t.OrderItem.FabricMeters, Act = t.ActualFabricMeters!.Value, t.ActualRecordedAtUtc }).ToListAsync(ct);
        var usable = rows.Where(x => x.Est > 0).ToList();
        var itemIds = usable.Select(x => (Guid?)x.ItemId).ToList();
        var calcs = (await db.CalculationHistory.AsNoTracking().Where(c => itemIds.Contains(c.OrderItemId)).Select(c => new { c.OrderItemId, c.RuleId, c.RuleVersion, c.CreatedAtUtc }).ToListAsync(ct))
            .GroupBy(c => c.OrderItemId).ToDictionary(g => g.Key!.Value, g => g.OrderByDescending(c => c.CreatedAtUtc).First());
        var ruleIds = calcs.Values.Where(c => c.RuleId != null).Select(c => c.RuleId!.Value).Distinct().ToList();
        var rules = await db.ConsumptionRules.AsNoTracking().Where(x => ruleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        double Var(decimal est, decimal act) => est == 0 ? 0 : Math.Round((double)((act - est) / est * 100m), 1);
        var estTotal = usable.Sum(x => x.Est); var actTotal = usable.Sum(x => x.Act);
        var overBy10 = usable.Count(x => Var(x.Est, x.Act) > 10);
        var avgVar = Var(estTotal, actTotal);

        var kpis = new List<ReportKpi>
        {
            new("Garments measured", usable.Count, "number", rows.Count > usable.Count ? $"{rows.Count - usable.Count} without an estimate were skipped" : null),
            new("Estimated fabric", (double)estTotal, "meters"),
            new("Actual fabric used", (double)actTotal, "meters"),
            new("Overall variance", avgVar, "percent", avgVar > 0 ? "More fabric used than estimated" : "Less fabric used than estimated", Math.Abs(avgVar) <= 5 ? "good" : Math.Abs(avgVar) <= 10 ? "warn" : "bad"),
            new("More than 10% over", overBy10, "number", null, overBy10 > 0 ? "warn" : "good"),
        };
        var byGarment = usable.GroupBy(x => x.Garment).Select(g => new { g.Key, N = g.Count(), E = g.Sum(x => x.Est), A = g.Sum(x => x.Act) }).OrderByDescending(x => Math.Abs(x.A - x.E)).ToList();
        var points = byGarment.Select(g => P(("garment", g.Key), ("estimated", Math.Round(g.E, 2)), ("actual", Math.Round(g.A, 2)))).ToList();
        string RuleName(Guid itemId) => calcs.TryGetValue(itemId, out var c) && c.RuleId != null && rules.TryGetValue(c.RuleId.Value, out var n) ? $"{n} (v{c.RuleVersion})" : "No rule recorded";

        return Make("fabric-variance", kpis,
            [new("garments", "Estimated vs actual fabric by garment (metres)", "bar", "garment", ["estimated", "actual"], ["Estimated", "Actual"], "meters", points)],
            [
                T("garments", "By garment", ["Garment", "Garments", "Estimated (m)", "Actual (m)", "Variance (m)", "Variance %"], ["text", "int", "meters", "meters", "meters", "percent"], byGarment.Select(g => new object?[] { g.Key, g.N, g.E, g.A, g.A - g.E, Var(g.E, g.A) })),
                T("rules", "By consumption rule (use this to tune rules)", ["Rule", "Garments", "Estimated (m)", "Actual (m)", "Variance %"], ["text", "int", "meters", "meters", "percent"],
                    usable.GroupBy(x => RuleName(x.ItemId)).Select(g => new { g.Key, N = g.Count(), E = g.Sum(x => x.Est), A = g.Sum(x => x.Act) }).OrderByDescending(x => Math.Abs(Var(x.E, x.A))).Select(g => new object?[] { g.Key, g.N, g.E, g.A, Var(g.E, g.A) })),
                T("worst", "Largest overruns", ["Order", "Garment", "Estimated (m)", "Actual (m)", "Over by (m)", "Over by %"], ["text", "text", "meters", "meters", "meters", "percent"],
                    usable.OrderByDescending(x => x.Act - x.Est).Take(20).Select(x => new object?[] { x.Order, x.Garment, x.Est, x.Act, x.Act - x.Est, Var(x.Est, x.Act) })),
            ],
            "Actual fabric is entered by the production tailor when cutting finishes. Stock is issued at the estimated quantity, so differences are reconciled through stock adjustments, not automatically.");
    }

    // ============================================================ Inventory
    private async Task<ReportResult> Inventory(Range r, CancellationToken ct)
    {
        var fabrics = await db.FabricVariants.AsNoTracking().Where(f => f.IsActive).Select(f => new { f.Id, f.Sku, f.Name, Type = f.FabricType!.Name, f.WidthInches, f.PricePerMeter, f.StockMeters, f.ReservedMeters, f.ReorderLevel }).ToListAsync(ct);
        var moves = await db.StockTransactions.AsNoTracking().Where(s => s.CreatedAtUtc >= r.Start && s.CreatedAtUtc < r.End).Select(s => new { s.FabricVariantId, s.Type, s.QuantityMeters }).ToListAsync(ct);
        var issued = moves.Where(m => m.Type == StockTransactionType.Issue).GroupBy(m => m.FabricVariantId).ToDictionary(g => g.Key, g => g.Sum(m => m.QuantityMeters));

        var rows = fabrics.Select(f =>
        {
            var avail = f.StockMeters - f.ReservedMeters;
            var used = issued.GetValueOrDefault(f.Id);
            var perDay = used / r.Days;
            return new { f, Avail = avail, Value = f.StockMeters * f.PricePerMeter, Used = used, Cover = perDay > 0 ? Math.Round((double)(avail / perDay), 0) : (double?)null, Status = avail <= 0 ? "Out of stock" : avail <= f.ReorderLevel ? "Reorder" : "OK" };
        }).OrderBy(x => x.Status == "OK" ? 2 : x.Status == "Reorder" ? 1 : 0).ThenBy(x => x.f.Name).ToList();

        var low = rows.Count(x => x.Status != "OK");
        var kpis = new List<ReportKpi>
        {
            new("Fabrics in catalogue", rows.Count, "number"),
            new("Stock on hand", (double)rows.Sum(x => x.f.StockMeters), "meters"),
            new("Stock value", (double)rows.Sum(x => x.Value), "money", "At current selling price"),
            new("Reserved for orders", (double)rows.Sum(x => x.f.ReservedMeters), "meters"),
            new("Need reordering", low, "number", "At or below reorder level", low > 0 ? "warn" : "good"),
        };
        var points = rows.OrderByDescending(x => x.Value).Take(10).Select(x => P(("fabric", x.f.Name), ("available", Math.Round(x.Avail, 2)), ("reserved", Math.Round(x.f.ReservedMeters, 2)))).ToList();

        return Make("inventory", kpis,
            [new("stock", "Top 10 fabrics by stock value (metres)", "stacked", "fabric", ["available", "reserved"], ["Available", "Reserved"], "meters", points)],
            [
                T("fabrics", "Fabric stock", ["SKU", "Fabric", "Type", "Width (in)", "On hand (m)", "Reserved (m)", "Available (m)", "Reorder at (m)", "Value", "Used in period (m)", "Days of cover", "Status"],
                    ["text", "text", "text", "number", "meters", "meters", "meters", "meters", "money", "meters", "number", "text"],
                    rows.Select(x => new object?[] { x.f.Sku, x.f.Name, x.f.Type, x.f.WidthInches, x.f.StockMeters, x.f.ReservedMeters, x.Avail, x.f.ReorderLevel, x.Value, x.Used, x.Cover, x.Status })),
                T("movements", "Stock movements in the period", ["Movement", "Transactions", "Metres"], ["text", "int", "meters"],
                    moves.GroupBy(m => m.Type).OrderBy(g => g.Key).Select(g => new object?[] { Human(g.Key.ToString()), g.Count(), g.Sum(m => m.QuantityMeters) })),
            ],
            "Stock, value and reorder status are as of now; 'used' and movements cover the selected period. Days of cover = available stock ÷ average daily use in the period.");
    }

    // ============================================================ Visit performance
    private async Task<ReportResult> Visits(Range r, CancellationToken ct)
    {
        var visits = await db.VisitTasks.AsNoTracking().Where(v => v.ScheduledStartUtc >= r.Start && v.ScheduledStartUtc < r.End)
            .Select(v => new { v.AssistantTailorId, v.Status, v.ScheduledStartUtc, v.ArrivedAtUtc, v.CompletedAtUtc, v.FailureReason }).ToListAsync(ct);
        var names = await db.Users.AsNoTracking().Where(u => u.Role == UserRole.AssistantTailor).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var vers = await db.MeasurementSetVersions.AsNoTracking().Where(v => v.Source == MeasurementSource.AssistantTailorVerified && v.CreatedAtUtc >= r.Start && v.CreatedAtUtc < r.End)
            .Select(v => new { v.Id, v.CreatedByUserId, Changed = db.MeasurementChanges.Any(c => c.VersionId == v.Id) }).ToListAsync(ct);

        bool Closed(VisitStatus s) => s is VisitStatus.Completed or VisitStatus.Failed or VisitStatus.Rescheduled;
        var closed = visits.Where(v => Closed(v.Status)).ToList();
        var completed = visits.Where(v => v.Status == VisitStatus.Completed).ToList();
        var arrived = visits.Where(v => v.ArrivedAtUtc != null).ToList();
        var grace = await settings.GetAsync<int>("visits.ontime_grace_minutes", ct);
        var onTime = arrived.Count(v => v.ArrivedAtUtc <= v.ScheduledStartUtc.AddMinutes(grace));
        var durations = completed.Where(v => v.ArrivedAtUtc != null && v.CompletedAtUtc != null).Select(v => (v.CompletedAtUtc!.Value - v.ArrivedAtUtc!.Value).TotalMinutes).ToList();

        var kpis = new List<ReportKpi>
        {
            new("Visits scheduled", visits.Count, "number"),
            new("Completion rate", Pct(completed.Count, closed.Count), "percent", $"{completed.Count} of {closed.Count} closed visits", closed.Count == 0 ? "neutral" : Pct(completed.Count, closed.Count) >= 90 ? "good" : "warn"),
            new("On-time arrival", Pct(onTime, arrived.Count), "percent", $"Arrived within {grace} min of the slot", arrived.Count == 0 ? "neutral" : Pct(onTime, arrived.Count) >= 85 ? "good" : "warn"),
            new("Average visit duration", Avg(durations), "number", "Minutes, arrival to completion"),
            new("Failed / rescheduled", closed.Count(v => v.Status != VisitStatus.Completed), "number", null, closed.Any(v => v.Status != VisitStatus.Completed) ? "warn" : "good"),
        };
        var perTailor = visits.GroupBy(v => v.AssistantTailorId).Select(g => new
        {
            Name = names.GetValueOrDefault(g.Key, "—"), Total = g.Count(),
            Done = g.Count(v => v.Status == VisitStatus.Completed), Failed = g.Count(v => v.Status == VisitStatus.Failed), Resched = g.Count(v => v.Status == VisitStatus.Rescheduled), Open = g.Count(v => !Closed(v.Status)),
            Arr = g.Where(v => v.ArrivedAtUtc != null).ToList(),
            Dur = g.Where(v => v.Status == VisitStatus.Completed && v.ArrivedAtUtc != null && v.CompletedAtUtc != null).Select(v => (v.CompletedAtUtc!.Value - v.ArrivedAtUtc!.Value).TotalMinutes).ToList(),
            Ver = vers.Where(x => x.CreatedByUserId == g.Key).ToList(),
        }).OrderByDescending(x => x.Total).ToList();
        var points = perTailor.Select(t => P(("tailor", t.Name), ("completed", t.Done), ("failed", t.Failed), ("rescheduled", t.Resched), ("open", t.Open))).ToList();

        return Make("visits", kpis,
            [new("tailors", "Visits by assistant tailor", "stacked", "tailor", ["completed", "failed", "rescheduled", "open"], ["Completed", "Failed", "Rescheduled", "Open"], "number", points)],
            [
                T("tailors", "Performance by assistant tailor", ["Tailor", "Visits", "Completed", "Failed", "Rescheduled", "Completion rate", "On-time arrival", "Avg duration (min)", "Garments verified", "With corrections"],
                    ["text", "int", "int", "int", "int", "percent", "percent", "number", "int", "percent"],
                    perTailor.Select(t => new object?[] { t.Name, t.Total, t.Done, t.Failed, t.Resched, Pct(t.Done, t.Done + t.Failed + t.Resched), Pct(t.Arr.Count(v => v.ArrivedAtUtc <= v.ScheduledStartUtc.AddMinutes(grace)), t.Arr.Count), Avg(t.Dur), t.Ver.Count, Pct(t.Ver.Count(x => x.Changed), t.Ver.Count) })),
                T("reasons", "Why visits failed or were rescheduled", ["Reason (as noted)", "Visits"], ["text", "int"],
                    visits.Where(v => (v.Status == VisitStatus.Failed || v.Status == VisitStatus.Rescheduled) && !string.IsNullOrWhiteSpace(v.FailureReason)).GroupBy(v => v.FailureReason!.Trim().ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(15).Select(g => new object?[] { g.Key, g.Count() })),
            ],
            "Visits are grouped by their scheduled day. 'With corrections' is the share of garments where the tailor changed at least one customer-entered value.");
    }

    // ============================================================ Workload (next 7 days)
    private async Task<ReportResult> Workload(CancellationToken ct)
    {
        var today = ToIst(DateTime.UtcNow).Date;
        var start = DateTime.SpecifyKind(today, DateTimeKind.Utc).AddMinutes(-IstMinutes);
        var end = start.AddDays(7);
        var visits = await db.VisitTasks.AsNoTracking().Where(v => v.ScheduledStartUtc >= start && v.ScheduledStartUtc < end && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled)
            .Select(v => new { v.AssistantTailorId, v.ScheduledStartUtc }).ToListAsync(ct);
        var staff = await db.StaffProfiles.AsNoTracking().Where(s => s.User!.Role == UserRole.AssistantTailor && s.User.IsActive).Select(s => new { s.UserId, s.User!.FullName, s.MaxDailyVisits, s.IsAvailable, s.ServiceArea }).ToListAsync(ct);
        var awaiting = await db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.VerificationPending, ct);

        var dayKeys = Enumerable.Range(0, 7).Select(i => today.AddDays(i)).ToList();
        var grid = staff.Select(s => new { s, Cells = dayKeys.Select(d => visits.Count(v => v.AssistantTailorId == s.UserId && Day(v.ScheduledStartUtc) == d.ToString("yyyy-MM-dd"))).ToArray() }).ToList();
        var capacity = staff.Where(s => s.IsAvailable).Sum(s => s.MaxDailyVisits) * 7;
        var booked = visits.Count;
        var overbooked = grid.Count(g => g.Cells.Any(c => c > g.s.MaxDailyVisits));

        var kpis = new List<ReportKpi>
        {
            new("Scheduled this week", booked, "number"),
            new("Capacity this week", capacity, "number", "Sum of daily limits of available tailors"),
            new("Utilisation", Pct(booked, capacity), "percent", null, capacity == 0 ? "neutral" : Pct(booked, capacity) > 90 ? "bad" : Pct(booked, capacity) > 70 ? "warn" : "good"),
            new("Orders awaiting a visit", awaiting, "number", "Verification pending, not yet assigned or scheduled", awaiting > 0 ? "warn" : "good"),
            new("Tailors over their limit", overbooked, "number", null, overbooked > 0 ? "bad" : "good"),
        };
        var points = dayKeys.Select((d, i) => P(("day", d.ToString("ddd d MMM")), ("visits", grid.Sum(g => g.Cells[i])), ("capacity", staff.Where(s => s.IsAvailable).Sum(s => s.MaxDailyVisits)))).ToList();
        var cols = new List<string> { "Tailor", "Area", "Daily limit" }; cols.AddRange(dayKeys.Select(d => d.ToString("ddd d MMM"))); cols.Add("Week total");
        var fmts = new List<string> { "text", "text", "int" }; fmts.AddRange(dayKeys.Select(_ => "int")); fmts.Add("int");

        return Make("workload", kpis,
            [new("days", "Scheduled visits vs capacity per day", "bar", "day", ["visits", "capacity"], ["Scheduled", "Capacity"], "number", points)],
            [T("grid", "Visits per tailor per day", [.. cols], [.. fmts], grid.Select(g => (object?[])[g.s.FullName, g.s.ServiceArea ?? "All areas", g.s.MaxDailyVisits, .. g.Cells.Cast<object?>(), g.Cells.Sum()]))],
            "Looks at the next seven days from today and ignores the date range. Tailors marked unavailable do not count towards capacity.");
    }

    // ============================================================ Measurement quality
    private async Task<ReportResult> MeasurementQuality(Range r, CancellationToken ct)
    {
        var changes = await db.MeasurementChanges.AsNoTracking().Where(c => c.ChangedAtUtc >= r.Start && c.ChangedAtUtc < r.End)
            .Select(c => new { c.MeasurementCode, c.PreviousValue, c.PreviousUnit, c.NewValue, c.NewUnit, c.ChangedByUserId, c.ChangedByRole, c.VersionId }).ToListAsync(ct);
        var labels = await db.MeasurementMasters.AsNoTracking().ToDictionaryAsync(m => m.Code, m => m.Label, ct);
        var names = await db.Users.AsNoTracking().Where(u => u.Role != UserRole.Customer).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var verified = await db.MeasurementSetVersions.AsNoTracking().Where(v => v.Source == MeasurementSource.AssistantTailorVerified && v.CreatedAtUtc >= r.Start && v.CreatedAtUtc < r.End)
            .Select(v => new { v.Id, v.CreatedByUserId, v.Status }).ToListAsync(ct);
        var withChange = verified.Count(v => changes.Any(c => c.VersionId == v.Id));
        var turn = await (from i in db.OrderItems
                          join v in db.MeasurementSetVersions on i.MeasurementVersionId equals v.Id
                          where v.Source == MeasurementSource.AssistantTailorVerified && v.CreatedAtUtc >= r.Start && v.CreatedAtUtc < r.End
                          select new { Verified = v.CreatedAtUtc, Requested = i.Order!.CreatedAtUtc }).ToListAsync(ct);
        var reviewed = await db.MeasurementSetVersions.AsNoTracking().Where(v => v.ApprovedAtUtc != null && v.ApprovedAtUtc >= r.Start && v.ApprovedAtUtc < r.End && v.Source == MeasurementSource.AssistantTailorVerified)
            .Select(v => new { v.CreatedAtUtc, Approved = v.ApprovedAtUtc }).ToListAsync(ct);
        var queue = await db.MeasurementSetVersions.AsNoTracking().CountAsync(v => v.Status == MeasurementVersionStatus.NeedsReview, ct);

        var deltas = changes.Select(c =>
        {
            double? prev = c.PreviousValue is null || c.PreviousUnit is null ? null : (double)Units.ToCm(c.PreviousValue.Value, c.PreviousUnit);
            double? now = c.NewValue is null || c.NewUnit is null ? null : (double)Units.ToCm(c.NewValue.Value, c.NewUnit);
            return new { c.MeasurementCode, c.ChangedByUserId, c.VersionId, Cm = prev is null || now is null ? (double?)null : now - prev, PrevCm = prev };
        }).ToList();

        var kpis = new List<ReportKpi>
        {
            new("Garments verified", verified.Count, "number"),
            new("With at least one correction", Pct(withChange, verified.Count), "percent", $"{withChange} garments · {changes.Count} field changes", verified.Count == 0 ? "neutral" : Pct(withChange, verified.Count) > 50 ? "warn" : "neutral"),
            new("Request to verified", Avg(turn.Select(t => (t.Verified - t.Requested).TotalHours)), "hours", "Average, from order request to tailor verification"),
            new("Review turnaround", Avg(reviewed.Select(t => (t.Approved!.Value - t.CreatedAtUtc).TotalHours)), "hours", $"{reviewed.Count} reviewed in period"),
            new("Waiting for review", queue, "number", "Right now", queue > 0 ? "warn" : "good"),
        };
        var byField = deltas.GroupBy(d => d.MeasurementCode).Select(g => new
        {
            Label = labels.GetValueOrDefault(g.Key, g.Key), N = g.Count(),
            Abs = Avg(g.Where(x => x.Cm != null).Select(x => Math.Abs(x.Cm!.Value))),
            Net = Avg(g.Where(x => x.Cm != null).Select(x => x.Cm!.Value)),
            Pct = Avg(g.Where(x => x.Cm != null && x.PrevCm > 0).Select(x => Math.Abs(x.Cm!.Value) / x.PrevCm!.Value * 100)),
        }).OrderByDescending(x => x.N).ToList();
        var points = byField.Take(10).Select(f => P(("field", f.Label), ("corrections", f.N))).ToList();

        return Make("measurement-quality", kpis,
            [new("fields", "Most-corrected measurements", "bar", "field", ["corrections"], ["Corrections"], "number", points)],
            [
                T("fields", "Corrections by measurement", ["Measurement", "Corrections", "Avg change (cm)", "Avg change %", "Net bias (cm)"], ["text", "int", "number", "percent", "number"], byField.Select(f => new object?[] { f.Label, f.N, f.Abs, f.Pct, f.Net })),
                T("staff", "By assistant tailor", ["Tailor", "Garments verified", "With corrections", "Field changes"], ["text", "int", "percent", "int"],
                    verified.GroupBy(v => v.CreatedByUserId).Select(g => new object?[] { names.GetValueOrDefault(g.Key, "—"), g.Count(), Pct(g.Count(v => changes.Any(c => c.VersionId == v.Id)), g.Count()), changes.Count(c => c.ChangedByUserId == g.Key) }).OrderByDescending(x => (int)x[1]!)),
                T("roles", "Who made the changes", ["Role", "Field changes"], ["text", "int"], changes.GroupBy(c => c.ChangedByRole).OrderByDescending(g => g.Count()).Select(g => new object?[] { Human(g.Key), g.Count() })),
            ],
            "Net bias is the average signed change: a positive number means customers typically under-measure that field. Request-to-verified covers garments whose verified version is still the current one on its order.");
    }
}

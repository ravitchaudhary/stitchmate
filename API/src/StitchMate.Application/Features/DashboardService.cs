using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

/// <param name="Severity">critical | warn | info</param>
/// <param name="Link">Admin app route that opens the affected records.</param>
public record AttentionItem(string Key, string Label, string Hint, int Count, string Severity, string Link);
/// <param name="Format">money | number</param>
public record DashKpi(string Key, string Label, double Value, string Format, double? Previous, string? PreviousLabel, string? Hint);
public record DashDay(string Day, int Orders, decimal? Collected);
public record PipelineStage(string Key, string Label, int Count);
public record ScheduleItem(Guid Id, Guid OrderId, string OrderNumber, string Customer, string Tailor, DateTime StartUtc, DateTime EndUtc, string Status, bool Late);
public record StockAlert(Guid Id, string Name, decimal Available, decimal ReorderLevel);
public record NameCount(string Name, int Count, decimal? Revenue);
public record DashboardDto(DateTime GeneratedAtUtc, string TodayIst, bool Finance, List<AttentionItem> Attention, List<DashKpi> Kpis, List<DashDay> Trend, List<PipelineStage> Pipeline,
    List<ScheduleItem>? Schedule, List<StockAlert>? LowStock, List<NameCount>? TopGarments, List<NameCount>? Corrections);

/// <summary>
/// The home page: what needs attention right now, today's numbers against a fair comparison, and the shape of the pipeline.
/// Every section is included only if the caller's role holds the permission to see it, so money never reaches roles that cannot see money.
/// All days are IST days.
/// </summary>
public class DashboardService(IAppDbContext db, ICurrentUser user, IPermissionService perms, ISettings settings)
{
    private static readonly OrderStatus[] Closed = [OrderStatus.Draft, OrderStatus.Delivered, OrderStatus.Completed, OrderStatus.Cancelled];
    private static readonly (string Key, string Label, OrderStatus[] Statuses)[] Stages =
    [
        ("verification", "Verification", [OrderStatus.VerificationPending, OrderStatus.VisitAssigned, OrderStatus.ReviewRequired]),
        ("quotation", "Awaiting payment", [OrderStatus.Verified, OrderStatus.Quoted, OrderStatus.AwaitingConfirmation]),
        ("preparation", "Fabric & prep", [OrderStatus.Confirmed, OrderStatus.FabricPending, OrderStatus.FabricReceived]),
        ("production", "In production", [OrderStatus.Cutting, OrderStatus.Stitching, OrderStatus.Finishing, OrderStatus.QualityCheck, OrderStatus.Rework]),
        ("delivery", "Ready & delivery", [OrderStatus.ReadyForCollection, OrderStatus.OutForDelivery]),
        ("hold", "On hold", [OrderStatus.OnHold]),
    ];

    private static readonly Dictionary<string, int> Sev = new() { ["critical"] = 0, ["warn"] = 1, ["info"] = 2 };

    public async Task<DashboardDto> GetAsync(CancellationToken ct)
    {
        var live = user.UserId is { } uid ? await perms.LiveUserAsync(uid, ct) : null;
        var has = live is { Active: true } l ? await perms.ForRoleAsync(l.Role, ct) : [];
        var finance = has.Contains("reports.finance");

        var now = DateTime.UtcNow;
        var today = Ist.DateOf(now);
        var todayStart = Ist.StartUtc(today); var tomorrow = Ist.StartUtc(today.AddDays(1));
        var yesterdayStart = Ist.StartUtc(today.AddDays(-1));
        var monthStart = Ist.StartUtc(new DateTime(today.Year, today.Month, 1));
        // Compare month-to-date with the same number of days of last month, so the first week of a month is not "down 80%".
        var prevMonthFirst = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
        var elapsed = (today - new DateTime(today.Year, today.Month, 1)).Days + 1;
        var prevStart = Ist.StartUtc(prevMonthFirst);
        var prevEnd = Ist.StartUtc(prevMonthFirst.AddDays(Math.Min(elapsed, DateTime.DaysInMonth(prevMonthFirst.Year, prevMonthFirst.Month))));
        var trendStart = Ist.StartUtc(today.AddDays(-29));

        // ---------------- orders
        var byStatus = await db.Orders.AsNoTracking().GroupBy(o => o.Status).Select(g => new { Status = g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Status, x => x.N, ct);
        int N(params OrderStatus[] s) => s.Sum(x => byStatus.GetValueOrDefault(x));
        var open = byStatus.Where(k => !Closed.Contains(k.Key)).Sum(k => k.Value);
        var created = await db.Orders.AsNoTracking().Where(o => o.CreatedAtUtc >= (prevStart < trendStart ? prevStart : trendStart)).Where(o => o.Status != OrderStatus.Draft).Select(o => o.CreatedAtUtc).ToListAsync(ct);
        int Created(DateTime a, DateTime b) => created.Count(c => c >= a && c < b);

        var kpis = new List<DashKpi>
        {
            new("orders-today", "New orders today", Created(todayStart, tomorrow), "number", Created(yesterdayStart, todayStart), "yesterday", null),
            new("orders-month", "New orders this month", Created(monthStart, tomorrow), "number", Created(prevStart, prevEnd), "same days last month", null),
            new("open", "Orders in progress", open, "number", null, null, $"{N(OrderStatus.OnHold)} on hold"),
        };

        // ---------------- money (only with reports.finance)
        var collectedByDay = new Dictionary<string, decimal>();
        if (finance)
        {
            var pays = await db.Payments.AsNoTracking().Where(p => p.Status == PaymentStatus.Succeeded && p.CompletedAtUtc >= (prevStart < trendStart ? prevStart : trendStart))
                .Select(p => new { p.Amount, At = p.CompletedAtUtc!.Value }).ToListAsync(ct);
            decimal Sum(DateTime a, DateTime b) => pays.Where(p => p.At >= a && p.At < b).Sum(p => p.Amount);
            foreach (var g in pays.Where(p => p.At >= trendStart).GroupBy(p => Ist.Day(p.At))) collectedByDay[g.Key] = g.Sum(p => p.Amount);
            var outstanding = await db.Orders.AsNoTracking().Where(o => o.ConfirmedAtUtc != null && !Closed.Contains(o.Status)).SumAsync(o => (decimal?)(o.TotalAmount - o.AmountPaid), ct) ?? 0;
            kpis.Insert(0, new("collected-today", "Collected today", (double)Sum(todayStart, tomorrow), "money", (double)Sum(yesterdayStart, todayStart), "yesterday", null));
            kpis.Insert(1, new("collected-month", "Collected this month", (double)Sum(monthStart, tomorrow), "money", (double)Sum(prevStart, prevEnd), "same days last month", null));
            kpis.Add(new("outstanding", "Balance still to collect", (double)outstanding, "money", null, null, "on confirmed, open orders"));
        }

        // ---------------- visits today
        List<ScheduleItem>? schedule = null;
        if (has.Contains("visits.view"))
        {
            var grace = await settings.GetAsync<int>("visits.ontime_grace_minutes", ct);
            var rows = await db.VisitTasks.AsNoTracking().Where(v => v.ScheduledStartUtc >= todayStart && v.ScheduledStartUtc < tomorrow).OrderBy(v => v.ScheduledStartUtc).Take(40)
                .Select(v => new { v.Id, v.OrderId, v.Order!.OrderNumber, Customer = v.Order.Customer!.User!.FullName, Tailor = v.AssistantTailor!.FullName, v.ScheduledStartUtc, v.ScheduledEndUtc, v.Status }).ToListAsync(ct);
            schedule = rows.Select(v => new ScheduleItem(v.Id, v.OrderId, v.OrderNumber, v.Customer, v.Tailor, v.ScheduledStartUtc, v.ScheduledEndUtc, v.Status.ToString(),
                v.Status is VisitStatus.Assigned or VisitStatus.Accepted && v.ScheduledStartUtc.AddMinutes(grace) < now)).ToList();
            var done = rows.Count(v => v.Status == VisitStatus.Completed);
            kpis.Add(new("visits-today", "Field visits today", rows.Count, "number", null, null, rows.Count == 0 ? "none scheduled" : $"{done} completed"));
        }

        // ---------------- trend (30 days)
        var trend = Enumerable.Range(0, 30).Select(i => today.AddDays(i - 29)).Select(d =>
        {
            var a = Ist.StartUtc(d); var b = Ist.StartUtc(d.AddDays(1)); var key = Ist.Day(d, true);
            return new DashDay(key, created.Count(c => c >= a && c < b), finance ? collectedByDay.GetValueOrDefault(key) : null);
        }).ToList();

        var pipeline = Stages.Select(s => new PipelineStage(s.Key, s.Label, N(s.Statuses))).ToList();

        // ---------------- needs attention
        var attention = new List<AttentionItem>();
        void Add(string key, string label, string hint, int count, string sev, string link) { if (count > 0) attention.Add(new(key, label, hint, count, sev, link)); }

        if (has.Contains("orders.view") || has.Contains("visits.assign"))
            Add("unassigned", "Paid orders waiting for a field person", "The customer has paid and is waiting for someone to be assigned.",
                await db.Orders.CountAsync(o => (o.Status == OrderStatus.Confirmed || o.Status == OrderStatus.FabricPending)
                    && !db.VisitTasks.Any(v => v.OrderId == o.Id && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled)
                    && o.Items.Any(i => !db.MeasurementSetVersions.Any(m => m.Id == i.MeasurementVersionId && (m.Status == MeasurementVersionStatus.Verified || m.Status == MeasurementVersionStatus.Approved))), ct), "warn", "/orders?status=Confirmed");
        if (has.Contains("visits.view"))
        {
            var grace = await settings.GetAsync<int>("visits.ontime_grace_minutes", ct);
            var late = (schedule ?? []).Count(s => s.Late);
            Add("late-visits", "Visits that should have started", $"Not started more than {grace} minutes after the scheduled time.", late, "critical", "/visits");
            var failed = await db.VisitTasks.CountAsync(v => v.Status == VisitStatus.Failed && v.ScheduledStartUtc >= now.AddDays(-7), ct);
            Add("failed-visits", "Failed visits in the last 7 days", "Customer not available or address problem; they need re-scheduling.", failed, "warn", "/visits");
        }
        if (has.Contains("orders.view"))
        {
            var critical = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
            var overdue = await db.Orders.CountAsync(o => o.ConfirmedAtUtc != null && !Closed.Contains(o.Status) && (o.PromisedAtUtc != null ? o.PromisedAtUtc < now : o.CreatedAtUtc < now.AddDays(-critical)), ct);
            Add("overdue", "Orders past their promised date", $"Not delivered by the date promised to the customer (orders without one: open more than {critical} days).", overdue, "critical", "/orders?flag=overdue");
            Add("quotes", "Customers who have not paid", "Price ready more than 3 days ago with no payment.",
                await db.Orders.CountAsync(o => (o.Status == OrderStatus.Quoted || o.Status == OrderStatus.AwaitingConfirmation) && o.UpdatedAtUtc < now.AddDays(-3), ct), "info", "/orders?status=AwaitingConfirmation");
            Add("uncollected", "Ready but not collected", "Finished more than 7 days ago.",
                await db.Orders.CountAsync(o => o.Status == OrderStatus.ReadyForCollection && o.UpdatedAtUtc < now.AddDays(-7), ct), "info", "/orders?status=ReadyForCollection");
        }
        if (has.Contains("production.view"))
            Add("rework", "Garments sent back for rework", "Failed quality check; waiting to be fixed.", N(OrderStatus.Rework), "warn", "/production");
        if (finance || has.Contains("orders.payment"))
            Add("payments", "Failed payments in the last 24 hours", "Customers whose online payment did not go through.", await db.Payments.CountAsync(p => p.Status == PaymentStatus.Failed && p.CreatedAtUtc >= now.AddHours(-24), ct), "warn", "/orders");

        // ---------------- stock, mix, corrections
        List<StockAlert>? low = null;
        if (has.Contains("fabric.view") && await settings.GetAsync<bool>("fabric.company_enabled", ct))
        {
            low = await db.FabricVariants.AsNoTracking().Where(f => f.IsActive && f.StockMeters - f.ReservedMeters <= f.ReorderLevel).OrderBy(f => f.StockMeters - f.ReservedMeters).Take(8)
                .Select(f => new StockAlert(f.Id, f.Name, f.StockMeters - f.ReservedMeters, f.ReorderLevel)).ToListAsync(ct);
            var total = await db.FabricVariants.CountAsync(f => f.IsActive && f.StockMeters - f.ReservedMeters <= f.ReorderLevel, ct);
            Add("stock", "Fabrics at or below reorder level", "Reorder before customers are told to wait.", total, "warn", "/fabrics");
        }

        List<NameCount>? top = null;
        if (has.Contains("orders.view"))
        {
            var items = await db.OrderItems.AsNoTracking().Where(i => i.Order!.CreatedAtUtc >= trendStart && i.Order.Status != OrderStatus.Cancelled && i.Order.Status != OrderStatus.Draft)
                .Select(i => new { Name = i.Garment!.Name, i.Quantity, i.LineTotal }).ToListAsync(ct);
            top = items.GroupBy(i => i.Name).Select(g => new NameCount(g.Key, g.Sum(x => x.Quantity), finance ? g.Sum(x => x.LineTotal) : null)).OrderByDescending(x => x.Count).Take(5).ToList();
        }

        List<NameCount>? corrections = null;
        if (has.Contains("measurements.review"))
            corrections = (await db.MeasurementChanges.AsNoTracking().GroupBy(c => c.MeasurementCode).Select(g => new { Code = g.Key, N = g.Count() }).OrderByDescending(x => x.N).Take(6).ToListAsync(ct))
                .Select(x => new NameCount(x.Code, x.N, null)).ToList();

        attention = attention.OrderBy(a => Sev[a.Severity]).ThenByDescending(a => a.Count).ToList();
        return new DashboardDto(now, Ist.Day(today, true), finance, attention, kpis, trend, pipeline, schedule, low, top, corrections);
    }
}

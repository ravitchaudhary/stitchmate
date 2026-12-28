using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

/// <param name="DeltaPct">Change against the previous period of the same length; null when there is nothing to compare with.</param>
/// <param name="LowerIsBetter">Lets the UI colour a rise in cancellations red and a rise in orders green.</param>
public record AnalyticsKpi(string Key, string Label, double Value, string Format, double? Previous, double? DeltaPct, string? Hint, bool LowerIsBetter = false);
public record FunnelStep(string Key, string Label, int Count, double PctOfStart, double? PctOfPrevious);
public record CycleStep(string Label, double? MedianDays, double? P90Days, int Samples);
public record MixSlice(string Group, string Label, int Count);
public record AnalyticsResult(DateTime GeneratedAtUtc, string From, string To, string PreviousFrom, string PreviousTo, string Granularity, bool Finance,
    List<AnalyticsKpi> Kpis, List<ReportChart> Charts, List<FunnelStep> Funnel, List<CycleStep> Cycle, List<MixSlice> Mix, List<ReportTable> Tables, List<string> Notes);

/// <summary>
/// Business analytics over a chosen period, always compared with the period just before it. Works on orders created in the period
/// (funnel, cycle time, mix) and on money events in the period (booked, collected). Money is returned only to roles holding reports.finance.
/// </summary>
public class AnalyticsService(IAppDbContext db, ICurrentUser user, IPermissionService perms)
{
    // How far an order has progressed. Cancelled and on-hold are not steps on the path.
    private static int Rank(OrderStatus s) => s switch
    {
        // The customer pays first (rank 2), then a field person verifies the measurements and the fabric is prepared (rank 3).
        OrderStatus.VerificationPending or OrderStatus.VisitAssigned or OrderStatus.ReviewRequired or OrderStatus.Verified or OrderStatus.Quoted or OrderStatus.AwaitingConfirmation => 1,
        OrderStatus.Confirmed => 2,
        OrderStatus.FabricPending or OrderStatus.FabricReceived => 3,
        OrderStatus.Cutting or OrderStatus.Stitching or OrderStatus.Finishing or OrderStatus.QualityCheck or OrderStatus.Rework => 4,
        OrderStatus.ReadyForCollection or OrderStatus.OutForDelivery => 5,
        OrderStatus.Delivered or OrderStatus.Completed => 6,
        _ => 0,
    };

    private static double Round(double v, int d = 1) => Math.Round(v, d);
    private static double Pct(double part, double whole) => whole <= 0 ? 0 : Round(part / whole * 100);
    private static double? Delta(double cur, double prev) => prev == 0 ? null : Round((cur - prev) / prev * 100);
    private static double Median(List<double> v) { if (v.Count == 0) return 0; var s = v.OrderBy(x => x).ToList(); return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }
    private static double P90(List<double> v) { if (v.Count == 0) return 0; var s = v.OrderBy(x => x).ToList(); return s[(int)Math.Ceiling(0.9 * s.Count) - 1]; }
    private static Dictionary<string, object?> P(params (string, object?)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);
    private static ReportTable T(string key, string title, string[] cols, string[] fmt, IEnumerable<object?[]> rows) => new(key, title, cols, fmt, rows.ToList());

    public async Task<AnalyticsResult> RunAsync(string? from, string? to, string? granularity, CancellationToken ct)
    {
        var live = user.UserId is { } uid ? await perms.LiveUserAsync(uid, ct) : null;
        var has = live is { Active: true } l ? await perms.ForRoleAsync(l.Role, ct) : [];
        if (!has.Contains("analytics.view")) throw AppException.Forbidden();
        var finance = has.Contains("reports.finance");

        var today = Ist.DateOf(DateTime.UtcNow);
        var t = string.IsNullOrWhiteSpace(to) ? today : ParseDay(to);
        var f = string.IsNullOrWhiteSpace(from) ? t.AddDays(-29) : ParseDay(from);
        if (f > t) throw new AppException("The start date must be on or before the end date.");
        if (t > today) t = today;
        var days = (int)(t - f).TotalDays + 1;
        if (days > 366) throw new AppException("Choose a range of at most one year.");
        var pf = f.AddDays(-days); var pt = f.AddDays(-1);
        var a = Ist.StartUtc(f); var b = Ist.StartUtc(t.AddDays(1)); var pa = Ist.StartUtc(pf);
        var gran = (granularity ?? "auto").ToLowerInvariant();
        if (gran is not ("day" or "week" or "month")) gran = days <= 45 ? "day" : days <= 200 ? "week" : "month";

        // ---------------- load
        var created = await db.Orders.AsNoTracking().Where(o => o.CreatedAtUtc >= pa && o.CreatedAtUtc < b && o.Status != OrderStatus.Draft)
            .Select(o => new { o.Id, o.CreatedAtUtc, o.Status, o.TotalAmount, o.ConfirmedAtUtc, o.FabricSource, o.FulfilmentType, o.CustomerProfileId, o.CancellationReason, o.AddressId }).ToListAsync(ct);
        var cur = created.Where(o => o.CreatedAtUtc >= a).ToList();
        var prv = created.Where(o => o.CreatedAtUtc < a).ToList();
        var history = await db.OrderStatusHistory.AsNoTracking().Where(h => db.Orders.Any(o => o.Id == h.OrderId && o.CreatedAtUtc >= pa && o.CreatedAtUtc < b && o.Status != OrderStatus.Draft))
            .Select(h => new { h.OrderId, h.Status, h.CreatedAtUtc }).ToListAsync(ct);
        var hist = history.GroupBy(h => h.OrderId).ToDictionary(g => g.Key, g => g.ToList());
        var confirmed = await db.Orders.AsNoTracking().Where(o => o.ConfirmedAtUtc >= pa && o.ConfirmedAtUtc < b && o.Status != OrderStatus.Cancelled).Select(o => new { o.Id, o.TotalAmount, At = o.ConfirmedAtUtc!.Value }).ToListAsync(ct);
        var pays = finance ? await db.Payments.AsNoTracking().Where(p => p.Status == PaymentStatus.Succeeded && p.CompletedAtUtc >= pa && p.CompletedAtUtc < b).Select(p => new { p.Amount, p.Method, At = p.CompletedAtUtc!.Value }).ToListAsync(ct) : null;

        int ReachedOf(Guid id, OrderStatus status, DateTime? confirmedAt)
        {
            var r = Rank(status);
            if (confirmedAt != null) r = Math.Max(r, 2);
            if (hist.TryGetValue(id, out var h)) foreach (var x in h) r = Math.Max(r, Rank(x.Status));
            return r;
        }
        var reachedCur = cur.ToDictionary(o => o.Id, o => ReachedOf(o.Id, o.Status, o.ConfirmedAtUtc));
        var reachedPrv = prv.ToDictionary(o => o.Id, o => ReachedOf(o.Id, o.Status, o.ConfirmedAtUtc));

        // ---------------- customers
        var newCust = await db.CustomerProfiles.AsNoTracking().Where(c => c.CreatedAtUtc >= pa && c.CreatedAtUtc < b).Select(c => c.CreatedAtUtc).ToListAsync(ct);
        var custIds = cur.Select(o => o.CustomerProfileId).Distinct().ToList();
        var earlier = (await db.Orders.AsNoTracking().Where(o => o.CreatedAtUtc < a && o.Status != OrderStatus.Draft && custIds.Contains(o.CustomerProfileId)).Select(o => o.CustomerProfileId).Distinct().ToListAsync(ct)).ToHashSet();
        var returning = custIds.Count(earlier.Contains);

        // ---------------- KPIs
        var bookedCur = confirmed.Where(c => c.At >= a).ToList(); var bookedPrv = confirmed.Where(c => c.At < a).ToList();
        int nCur = cur.Count, nPrv = prv.Count;
        double convCur = Pct(cur.Count(o => reachedCur[o.Id] >= 4), nCur), convPrv = Pct(prv.Count(o => reachedPrv[o.Id] >= 4), nPrv);
        double canCur = Pct(cur.Count(o => o.Status == OrderStatus.Cancelled), nCur), canPrv = Pct(prv.Count(o => o.Status == OrderStatus.Cancelled), nPrv);
        var ncCur = newCust.Count(c => c >= a); var ncPrv = newCust.Count(c => c < a);
        var kpis = new List<AnalyticsKpi>
        {
            new("orders", "Orders received", nCur, "number", nPrv, Delta(nCur, nPrv), null),
            new("confirmed", "Orders confirmed", bookedCur.Count, "number", bookedPrv.Count, Delta(bookedCur.Count, bookedPrv.Count), "deposit paid"),
        };
        if (finance && pays != null)
        {
            double bv = (double)bookedCur.Sum(x => x.TotalAmount), bvp = (double)bookedPrv.Sum(x => x.TotalAmount);
            double col = (double)pays.Where(p => p.At >= a).Sum(p => p.Amount), colp = (double)pays.Where(p => p.At < a).Sum(p => p.Amount);
            double aov = bookedCur.Count == 0 ? 0 : Round(bv / bookedCur.Count, 0), aovp = bookedPrv.Count == 0 ? 0 : Round(bvp / bookedPrv.Count, 0);
            kpis.Add(new("booked", "Booked value", bv, "money", bvp, Delta(bv, bvp), "total of confirmed orders"));
            kpis.Add(new("collected", "Cash collected", col, "money", colp, Delta(col, colp), "successful payments received"));
            kpis.Add(new("aov", "Average order value", aov, "money", aovp, Delta(aov, aovp), null));
        }
        kpis.Add(new("conversion", "Request → confirmed", convCur, "percent", convPrv, Delta(convCur, convPrv), "share of orders received that were confirmed"));
        kpis.Add(new("cancel", "Cancellation rate", canCur, "percent", canPrv, Delta(canCur, canPrv), $"{cur.Count(o => o.Status == OrderStatus.Cancelled)} cancelled", true));
        kpis.Add(new("customers", "New customers", ncCur, "number", ncPrv, Delta(ncCur, ncPrv), $"{returning} of {custIds.Count} ordering customers were returning"));

        // ---------------- trend
        DateTime Bucket(DateTime istDate) => gran == "day" ? istDate.Date : gran == "week" ? Ist.WeekStart(istDate) : new DateTime(istDate.Year, istDate.Month, 1);
        string Key(DateTime d) => gran == "month" ? d.ToString("yyyy-MM") : d.ToString("yyyy-MM-dd");
        var keys = new List<DateTime>();
        for (var d = Bucket(f); d <= t; d = gran == "day" ? d.AddDays(1) : gran == "week" ? d.AddDays(7) : d.AddMonths(1)) keys.Add(d);
        Dictionary<string, int> CountBy(IEnumerable<DateTime> utc) => utc.GroupBy(u => Key(Bucket(Ist.DateOf(u)))).ToDictionary(g => g.Key, g => g.Count());
        var createdBy = CountBy(cur.Select(o => o.CreatedAtUtc)); var confirmedBy = CountBy(bookedCur.Select(c => c.At));
        var charts = new List<ReportChart>
        {
            new("orders", $"Orders received and confirmed ({(gran == "day" ? "by day" : gran == "week" ? "by week, starting Monday" : "by month")})", "bar", "bucket", ["received", "confirmed"], ["Received", "Confirmed"], "int",
                keys.Select(k => P(("bucket", Key(k)), ("received", createdBy.GetValueOrDefault(Key(k))), ("confirmed", confirmedBy.GetValueOrDefault(Key(k))))).ToList()),
        };
        if (finance && pays != null)
        {
            var bookedBy = bookedCur.GroupBy(c => Key(Bucket(Ist.DateOf(c.At)))).ToDictionary(g => g.Key, g => g.Sum(x => x.TotalAmount));
            var paidBy = pays.Where(p => p.At >= a).GroupBy(p => Key(Bucket(Ist.DateOf(p.At)))).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            charts.Add(new("money", "Booked value and cash collected", "area", "bucket", ["booked", "collected"], ["Booked", "Collected"], "money",
                keys.Select(k => P(("bucket", Key(k)), ("booked", bookedBy.GetValueOrDefault(Key(k))), ("collected", paidBy.GetValueOrDefault(Key(k))))).ToList()));
        }

        // ---------------- funnel
        (string, string, int)[] steps = [("received", "Orders received", 1), ("confirmed", "Paid & confirmed", 2), ("prepared", "Fabric & measurements ready", 3), ("production", "In production", 4), ("ready", "Ready", 6), ("delivered", "Delivered", 7)];
        var funnel = new List<FunnelStep>(); int? prevCount = null; int start = 0;
        foreach (var (key, label, r) in steps)
        {
            var c = reachedCur.Values.Count(v => v >= r);
            if (key == "received") start = c;
            funnel.Add(new(key, label, c, Pct(c, start), prevCount is null ? null : Pct(c, prevCount.Value)));
            prevCount = c;
        }

        // ---------------- cycle time (orders received in the period that reached the step)
        DateTime? FirstAtRank(Guid id, int rank, DateTime? confirmedAt)
        {
            var times = hist.TryGetValue(id, out var h) ? h.Where(x => Rank(x.Status) >= rank).Select(x => (DateTime?)x.CreatedAtUtc).ToList() : [];
            if (rank == 2 && confirmedAt != null) times.Add(confirmedAt);
            return times.Count == 0 ? null : times.Min();
        }
        CycleStep Cycle(string label, int fromRank, int toRank)
        {
            var v = new List<double>();
            foreach (var o in cur)
            {
                var s = fromRank == 0 ? o.CreatedAtUtc : FirstAtRank(o.Id, fromRank, o.ConfirmedAtUtc);
                var e = FirstAtRank(o.Id, toRank, o.ConfirmedAtUtc);
                if (s != null && e != null && e >= s) v.Add((e.Value - s.Value).TotalDays);
            }
            return new(label, v.Count == 0 ? null : Round(Median(v)), v.Count == 0 ? null : Round(P90(v)), v.Count);
        }
        var cycle = new List<CycleStep>
        {
            Cycle("Order → paid", 0, 2), Cycle("Paid → production", 2, 4), Cycle("Production → ready", 4, 5), Cycle("Ready → delivered", 5, 6), Cycle("Whole journey: order → delivered", 0, 6),
        };

        // ---------------- mix
        var mix = new List<MixSlice>();
        mix.AddRange(cur.GroupBy(o => o.FabricSource).Select(g => new MixSlice("Fabric", g.Key == FabricSource.CompanyProvided ? "Our fabric" : "Customer's fabric", g.Count())));
        mix.AddRange(cur.GroupBy(o => o.FulfilmentType).Select(g => new MixSlice("Service", g.Key == FulfilmentType.HomeService ? "Home visit" : "Shop service", g.Count())));
        mix.Add(new("Customers", "New", custIds.Count - returning)); mix.Add(new("Customers", "Returning", returning));
        mix = mix.Where(m => m.Count > 0).ToList();

        // ---------------- tables
        var tables = new List<ReportTable>();
        var ids = cur.Select(o => o.Id).ToList();
        var items = await db.OrderItems.AsNoTracking().Where(i => i.Order!.CreatedAtUtc >= a && i.Order.CreatedAtUtc < b && i.Order.Status != OrderStatus.Draft && i.Order.Status != OrderStatus.Cancelled)
            .Select(i => new { Name = i.Garment!.Name, i.Quantity, i.LineTotal }).ToListAsync(ct);
        var garments = items.GroupBy(i => i.Name).Select(g => new { Name = g.Key, Units = g.Sum(x => x.Quantity), Rev = g.Sum(x => x.LineTotal) }).OrderByDescending(x => x.Units).ThenByDescending(x => x.Rev).ToList();
        var unitsTotal = garments.Sum(g => g.Units);
        tables.Add(finance
            ? T("garments", "Garments ordered", ["Garment", "Units", "Share", "Value"], ["text", "int", "percent", "money"], garments.Select(g => new object?[] { g.Name, g.Units, Pct(g.Units, unitsTotal), g.Rev }))
            : T("garments", "Garments ordered", ["Garment", "Units", "Share"], ["text", "int", "percent"], garments.Select(g => new object?[] { g.Name, g.Units, Pct(g.Units, unitsTotal) })));

        var addrIds = cur.Where(o => o.AddressId != null).Select(o => o.AddressId!.Value).Distinct().ToList();
        var addr = await db.CustomerAddresses.AsNoTracking().Where(x => addrIds.Contains(x.Id)).Select(x => new { x.Id, x.ServiceAreaId }).ToDictionaryAsync(x => x.Id, x => x.ServiceAreaId, ct);
        var areaNames = await db.ServiceAreas.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        string Area(Guid? addressId) => addressId != null && addr.TryGetValue(addressId.Value, out var sa) && sa != null && areaNames.TryGetValue(sa.Value, out var n) ? n : "No service area (shop / unknown)";
        var areas = cur.GroupBy(o => Area(o.AddressId)).Select(g => new { Area = g.Key, N = g.Count() }).OrderByDescending(x => x.N).ToList();
        tables.Add(T("areas", "Orders by service area", ["Area", "Orders", "Share"], ["text", "int", "percent"], areas.Select(x => new object?[] { x.Area, x.N, Pct(x.N, nCur) })));

        if (finance && pays != null)
        {
            var spend = bookedCur.Join(cur, c => c.Id, o => o.Id, (c, o) => new { o.CustomerProfileId, c.TotalAmount }).GroupBy(x => x.CustomerProfileId).Select(g => new { Id = g.Key, Orders = g.Count(), Value = g.Sum(x => x.TotalAmount) })
                .OrderByDescending(x => x.Value).Take(10).ToList();
            var sIds = spend.Select(s => s.Id).ToList();
            var names = await db.CustomerProfiles.AsNoTracking().Where(c => sIds.Contains(c.Id)).Select(c => new { c.Id, c.User!.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
            tables.Add(T("customers", "Top customers by value", ["Customer", "Orders", "Value", "Returning"], ["text", "int", "money", "text"], spend.Select(s => new object?[] { names.GetValueOrDefault(s.Id) ?? "—", s.Orders, s.Value, earlier.Contains(s.Id) ? "Yes" : "New" })));
            var methods = pays.Where(p => p.At >= a).GroupBy(p => p.Method).Select(g => new { M = g.Key.ToString(), N = g.Count(), V = g.Sum(x => x.Amount) }).OrderByDescending(x => x.V).ToList();
            tables.Add(T("methods", "Collections by payment method", ["Method", "Payments", "Amount", "Share"], ["text", "int", "money", "percent"], methods.Select(m => new object?[] { m.M, m.N, m.V, Pct((double)m.V, (double)methods.Sum(x => x.V)) })));
        }

        var reasons = cur.Where(o => o.Status == OrderStatus.Cancelled).GroupBy(o => string.IsNullOrWhiteSpace(o.CancellationReason) ? "No reason given" : o.CancellationReason!.Trim()).Select(g => new { R = g.Key, N = g.Count() }).OrderByDescending(x => x.N).Take(10).ToList();
        tables.Add(T("cancellations", "Why orders were cancelled", ["Reason", "Orders"], ["text", "int"], reasons.Select(x => new object?[] { x.R, x.N })));

        var notes = new List<string>
        {
            "Orders received, the funnel, cycle times and the mix count orders created in the period. Booked value counts orders confirmed in the period; cash collected counts successful payments received in the period.",
            "Orders created recently have not had time to progress, so conversion looks lower for short or very recent ranges. Compare like with like (for example 30 days against the previous 30).",
            "Change is shown against the previous period of the same length: " + $"{Ist.Day(pf, true)} to {Ist.Day(pt, true)}.",
        };
        if (!finance) notes.Add("Money figures are hidden because your role does not have the sales & collections permission.");
        return new AnalyticsResult(DateTime.UtcNow, Ist.Day(f, true), Ist.Day(t, true), Ist.Day(pf, true), Ist.Day(pt, true), gran, finance, kpis, charts, funnel, cycle, mix, tables, notes);
    }

    private static DateTime ParseDay(string s) => DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : throw new AppException("Dates must look like 2026-11-25.");
}

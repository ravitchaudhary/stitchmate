using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record OrderFilter(string? Q, string? Stage, string? Status, string? From, string? To, string? Fulfilment, string? Fabric, string? Payment, string? Flag, Guid? CustomerId, string? Sort, int Page = 1, int PageSize = 15);
public record BoardRow(Guid Id, string OrderNumber, Guid CustomerId, string CustomerName, string Status, string Stage, int Items, string Garments, string FabricSource, string FulfilmentType,
    decimal? Total, decimal? Paid, decimal? Balance, DateTime CreatedAtUtc, int AgeDays, DateTime? PromisedAtUtc, bool IsRush, string? Next, List<string> Flags, DateTime LastChangeUtc);
public record BoardList(IReadOnlyList<BoardRow> Items, int Total, int Page, int PageSize, bool Money);
public record BoardCounts(Dictionary<string, int> Stages, int Open, int Overdue, int NeedsAction, int Rush, int PaymentDue);
public record OrderNoteDto(Guid Id, string Text, string Author, DateTime CreatedAtUtc, bool Mine);
public record OrderOverview(Guid CustomerId, string CustomerName, string CustomerPhone, DateTime? PromisedAtUtc, bool IsRush, string? Next, List<string> Flags, List<OrderNoteDto> Notes, bool CanNote, bool CanSchedule, bool CanExport, bool Money);
public record OrderEvent(DateTime AtUtc, string Kind, string Title, string? Detail, string? By);
public record SetDueDateRequest(string Date, string Reason);
public record SetRushRequest(bool Rush, string Reason);

/// <summary>
/// The order board and order workspace for staff: find and prioritise orders, see what each needs next, promise dates, rush flags,
/// private notes and one combined activity trail. Prices and payments are returned only to roles that may see money.
/// </summary>
public class OrderManagementService(IAppDbContext db, ICurrentUser user, IPermissionService perms, ISettings settings)
{
    private static readonly OrderStatus[] Closed = [OrderStatus.Draft, OrderStatus.Delivered, OrderStatus.Completed, OrderStatus.Cancelled];
    private static readonly (string Key, string Label, OrderStatus[] Statuses)[] Stages =
    [
        ("verification", "Verification", [OrderStatus.VerificationPending, OrderStatus.VisitAssigned, OrderStatus.ReviewRequired]),
        ("quotation", "Awaiting payment", [OrderStatus.Verified, OrderStatus.Quoted, OrderStatus.AwaitingConfirmation]),
        ("preparation", "Fabric & prep", [OrderStatus.Confirmed, OrderStatus.FabricPending, OrderStatus.FabricReceived]),
        ("production", "In production", [OrderStatus.Cutting, OrderStatus.Stitching, OrderStatus.Finishing, OrderStatus.QualityCheck, OrderStatus.Rework]),
        ("delivery", "Ready & delivery", [OrderStatus.ReadyForCollection, OrderStatus.OutForDelivery, OrderStatus.Delivered]),
        ("hold", "On hold", [OrderStatus.OnHold]),
        ("done", "Completed", [OrderStatus.Completed]),
        ("cancelled", "Cancelled", [OrderStatus.Cancelled]),
    ];
    private static readonly OrderStatus[] NeedsAction = [OrderStatus.VerificationPending, OrderStatus.ReviewRequired, OrderStatus.Verified, OrderStatus.Confirmed, OrderStatus.FabricReceived, OrderStatus.Rework, OrderStatus.Delivered, OrderStatus.OnHold];
    private static string StageOf(OrderStatus s) => Stages.First(x => x.Statuses.Contains(s)).Key;

    private async Task<HashSet<string>> MineAsync(CancellationToken ct)
    {
        var live = user.UserId is { } id ? await perms.LiveUserAsync(id, ct) : null;
        return live is { Active: true } l ? await perms.ForRoleAsync(l.Role, ct) : [];
    }
    private static bool Money(HashSet<string> h) => h.Contains("orders.quote") || h.Contains("orders.payment") || h.Contains("reports.finance");
    private static void Need(HashSet<string> has, string perm) { if (!has.Contains(perm)) throw AppException.Forbidden(); }

    private sealed class R
    {
        public Guid Id { get; set; } public string Number { get; set; } = ""; public Guid CustomerId { get; set; } public string Customer { get; set; } = "";
        public OrderStatus Status { get; set; } public FabricSource Fabric { get; set; } public FulfilmentType Service { get; set; }
        public decimal Total { get; set; } public decimal Paid { get; set; } public QuotationStatus Quote { get; set; } public bool Unverified { get; set; } public bool HasVisit { get; set; }
        public DateTime Created { get; set; } public DateTime? Updated { get; set; } public DateTime? Promised { get; set; } public DateTime? Confirmed { get; set; } public bool Rush { get; set; } public int Items { get; set; }
    }

    private IQueryable<R> Base() => db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Draft).Select(o => new R
    {
        Id = o.Id, Number = o.OrderNumber, CustomerId = o.CustomerProfileId, Customer = o.Customer!.User!.FullName, Status = o.Status, Fabric = o.FabricSource, Service = o.FulfilmentType,
        Total = o.TotalAmount, Paid = o.AmountPaid, Quote = o.QuotationStatus, Unverified = o.Items.Any(i => !db.MeasurementSetVersions.Any(v => v.Id == i.MeasurementVersionId && (v.Status == MeasurementVersionStatus.Verified || v.Status == MeasurementVersionStatus.Approved))),
        HasVisit = db.VisitTasks.Any(v => v.OrderId == o.Id && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled), Created = o.CreatedAtUtc, Updated = o.UpdatedAtUtc, Promised = o.PromisedAtUtc, Confirmed = o.ConfirmedAtUtc, Rush = o.IsRush, Items = o.Items.Count,
    });

    private static IQueryable<R> Overdue(IQueryable<R> q, DateTime now, int criticalDays) =>
        q.Where(o => !Closed.Contains(o.Status) && o.Confirmed != null && (o.Promised != null ? o.Promised < now : o.Created < now.AddDays(-criticalDays)));

    private async Task<IQueryable<R>> FilterAsync(OrderFilter f, DateTime now, CancellationToken ct)
    {
        var q = Base();
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var s = f.Q.Trim();
            q = q.Where(o => o.Number.Contains(s) || o.Customer.Contains(s) || db.CustomerProfiles.Any(c => c.Id == o.CustomerId && (c.User!.Email.Contains(s) || c.User.Phone.Contains(s))));
        }
        if (!string.IsNullOrWhiteSpace(f.Status) && Enum.TryParse<OrderStatus>(f.Status, out var st)) q = q.Where(o => o.Status == st);
        else if (!string.IsNullOrWhiteSpace(f.Stage))
        {
            if (f.Stage == "open") q = q.Where(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled);
            else if (Stages.FirstOrDefault(x => x.Key == f.Stage) is { Statuses: not null } g && g.Key == f.Stage) { var set = g.Statuses; q = q.Where(o => set.Contains(o.Status)); }
        }
        if (!string.IsNullOrWhiteSpace(f.From) && DateTime.TryParseExact(f.From, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var from)) { var a = Ist.StartUtc(from); q = q.Where(o => o.Created >= a); }
        if (!string.IsNullOrWhiteSpace(f.To) && DateTime.TryParseExact(f.To, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var to)) { var b = Ist.StartUtc(to.AddDays(1)); q = q.Where(o => o.Created < b); }
        if (Enum.TryParse<FulfilmentType>(f.Fulfilment, out var ful)) q = q.Where(o => o.Service == ful);
        if (Enum.TryParse<FabricSource>(f.Fabric, out var fab)) q = q.Where(o => o.Fabric == fab);
        if (f.CustomerId != null) q = q.Where(o => o.CustomerId == f.CustomerId);
        q = f.Payment switch
        {
            "unquoted" => q.Where(o => o.Total == 0 && o.Status != OrderStatus.Cancelled),
            "unpaid" => q.Where(o => o.Total > 0 && o.Paid == 0 && o.Status != OrderStatus.Cancelled),
            "partial" => q.Where(o => o.Paid > 0 && o.Paid < o.Total && o.Status != OrderStatus.Cancelled),
            "paid" => q.Where(o => o.Total > 0 && o.Paid >= o.Total),
            "due" => q.Where(o => o.Total > 0 && o.Paid < o.Total && o.Confirmed != null && !Closed.Contains(o.Status) || o.Total > 0 && o.Paid < o.Total && (o.Status == OrderStatus.Delivered)),
            _ => q,
        };
        if (f.Flag == "overdue") q = Overdue(q, now, await settings.GetAsync<int>("orders.ageing_critical_days", ct));
        else if (f.Flag == "rush") q = q.Where(o => o.Rush && !Closed.Contains(o.Status));
        else if (f.Flag == "attention") q = q.Where(o => NeedsAction.Contains(o.Status));
        return q;
    }

    private static IQueryable<R> Sort(IQueryable<R> q, string? sort, bool money) => sort switch
    {
        "oldest" => q.OrderBy(o => o.Created),
        "due" => q.OrderBy(o => o.Promised == null).ThenBy(o => o.Promised),
        "value" when money => q.OrderByDescending(o => o.Total),
        "balance" when money => q.OrderByDescending(o => o.Total - o.Paid),
        "customer" => q.OrderBy(o => o.Customer),
        _ => q.OrderByDescending(o => o.Rush && !Closed.Contains(o.Status)).ThenByDescending(o => o.Created),
    };

    public static string? NextStep(OrderStatus s, QuotationStatus quote, FabricSource fabric, decimal balance, bool unverified = false, bool hasVisit = false) => s switch
    {
        OrderStatus.VerificationPending => "Assign a field visit",
        OrderStatus.VisitAssigned => "Waiting for the measurement visit",
        OrderStatus.ReviewRequired => "Review the measurement corrections",
        OrderStatus.Verified => "Verify the remaining measurements",
        OrderStatus.Quoted => "Waiting for the customer to pay",
        OrderStatus.AwaitingConfirmation => "Waiting for the customer to pay (or record a payment)",
        OrderStatus.Confirmed when unverified && !hasVisit => "Assign a field person to measure",
        OrderStatus.Confirmed when unverified => "Waiting for the field visit",
        OrderStatus.Confirmed => fabric == FabricSource.CustomerProvided ? "Receive the customer's fabric" : "Assign to production",
        OrderStatus.FabricPending => "Receive the customer's fabric",
        OrderStatus.FabricReceived => "Assign to production",
        OrderStatus.Cutting or OrderStatus.Stitching or OrderStatus.Finishing => "In production",
        OrderStatus.QualityCheck => "Quality check in progress",
        OrderStatus.Rework => "Rework in progress",
        OrderStatus.ReadyForCollection => balance > 0 ? "Collect the balance and hand over" : "Hand over to the customer",
        OrderStatus.OutForDelivery => "Confirm delivery",
        OrderStatus.Delivered => balance > 0 ? "Collect the balance, then complete" : "Mark as completed",
        OrderStatus.OnHold => "Resume or cancel",
        _ => null,
    };

    private static List<string> FlagsOf(R o, DateTime now, int critical)
    {
        var f = new List<string>(); var open = !Closed.Contains(o.Status);
        if (o.Rush && open) f.Add("Rush");
        if (open && o.Confirmed != null && (o.Promised != null ? o.Promised < now : o.Created < now.AddDays(-critical))) f.Add("Overdue");
        else if (open && o.Promised != null && o.Promised < now.AddDays(2)) f.Add("Due soon");
        if (o.Status == OrderStatus.OnHold) f.Add("On hold");
        if (o.Status == OrderStatus.Rework) f.Add("Rework");
        if (o.Status == OrderStatus.AwaitingConfirmation && o.Quote == QuotationStatus.Accepted) f.Add("Deposit due");
        else if (o.Total > 0 && o.Paid < o.Total && o.Status is OrderStatus.ReadyForCollection or OrderStatus.OutForDelivery or OrderStatus.Delivered) f.Add("Balance due");
        if (o.Status is OrderStatus.Quoted or OrderStatus.AwaitingConfirmation && (o.Updated ?? o.Created) < now.AddDays(-3)) f.Add("Payment pending");
        return f;
    }

    public async Task<BoardList> ListAsync(OrderFilter f, CancellationToken ct)
    {
        var has = await MineAsync(ct); Need(has, "orders.view");
        var money = Money(has); var now = DateTime.UtcNow; var critical = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        var q = await FilterAsync(f, now, ct);
        var page = Math.Max(1, f.Page); var size = Math.Clamp(f.PageSize, 5, 100);
        var total = await q.CountAsync(ct);
        var rows = await Sort(q, f.Sort, money).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var names = (await db.OrderItems.AsNoTracking().Where(i => ids.Contains(i.OrderId)).Select(i => new { i.OrderId, Name = i.Garment!.Name, i.Quantity }).ToListAsync(ct)).GroupBy(x => x.OrderId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Take(2).Select(x => x.Quantity > 1 ? $"{x.Name} ×{x.Quantity}" : x.Name)) + (g.Count() > 2 ? $" +{g.Count() - 2} more" : ""));
        var items = rows.Select(r => new BoardRow(r.Id, r.Number, r.CustomerId, r.Customer, r.Status.ToString(), StageOf(r.Status), r.Items, names.GetValueOrDefault(r.Id) ?? "", r.Fabric.ToString(), r.Service.ToString(),
            money ? r.Total : null, money ? r.Paid : null, money ? r.Total - r.Paid : null, r.Created, (int)(now - r.Created).TotalDays, r.Promised, r.Rush, NextStep(r.Status, r.Quote, r.Fabric, r.Total - r.Paid, r.Unverified, r.HasVisit), FlagsOf(r, now, critical), r.Updated ?? r.Created)).ToList();
        return new BoardList(items, total, page, size, money);
    }

    public async Task<BoardCounts> CountsAsync(CancellationToken ct)
    {
        Need(await MineAsync(ct), "orders.view");
        var now = DateTime.UtcNow; var critical = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        var by = await Base().GroupBy(o => o.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var stages = Stages.ToDictionary(s => s.Key, s => s.Statuses.Sum(x => by.GetValueOrDefault(x)));
        var open = by.Where(k => !Closed.Contains(k.Key)).Sum(k => k.Value);
        var due = await Base().CountAsync(o => o.Total > 0 && o.Paid < o.Total && o.Status != OrderStatus.Cancelled && (o.Confirmed != null && !Closed.Contains(o.Status) || o.Status == OrderStatus.Delivered), ct);
        return new BoardCounts(stages, open, await Overdue(Base(), now, critical).CountAsync(ct), NeedsAction.Sum(s => by.GetValueOrDefault(s)), await Base().CountAsync(o => o.Rush && !Closed.Contains(o.Status), ct), due);
    }

    // ============================================================ one order
    public async Task<OrderOverview> OverviewAsync(Guid id, CancellationToken ct)
    {
        var has = await MineAsync(ct); Need(has, "orders.view");
        var now = DateTime.UtcNow; var critical = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        var r = await Base().FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw AppException.NotFound("Order");
        var phone = await db.CustomerProfiles.AsNoTracking().Where(c => c.Id == r.CustomerId).Select(c => c.User!.Phone).FirstAsync(ct);
        var notes = await db.OrderNotes.AsNoTracking().Where(n => n.OrderId == id).OrderByDescending(n => n.CreatedAtUtc).Take(50).ToListAsync(ct);
        var ids = notes.Select(n => n.AuthorUserId).Distinct().ToList(); var me = user.RequireUserId();
        var authors = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new OrderOverview(r.CustomerId, r.Customer, phone, r.Promised, r.Rush, NextStep(r.Status, r.Quote, r.Fabric, r.Total - r.Paid, r.Unverified, r.HasVisit), FlagsOf(r, now, critical),
            notes.Select(n => new OrderNoteDto(n.Id, n.Text, authors.GetValueOrDefault(n.AuthorUserId) ?? "Former staff member", n.CreatedAtUtc, n.AuthorUserId == me)).ToList(),
            has.Contains("orders.notes"), has.Contains("orders.status"), has.Contains("orders.export"), Money(has));
    }

    public async Task<List<OrderEvent>> ActivityAsync(Guid id, CancellationToken ct)
    {
        var has = await MineAsync(ct); Need(has, "orders.view"); var money = Money(has);
        if (!await db.Orders.AnyAsync(o => o.Id == id, ct)) throw AppException.NotFound("Order");
        var key = id.ToString();
        var ev = new List<(DateTime At, string Kind, string Title, string? Detail, Guid? By)>();

        foreach (var h in await db.OrderStatusHistory.AsNoTracking().Where(h => h.OrderId == id).ToListAsync(ct))
            ev.Add((h.CreatedAtUtc, "status", Human(h.Status.ToString()), h.Note, h.ChangedByUserId));
        foreach (var p in await db.Payments.AsNoTracking().Where(p => p.OrderId == id && p.Status != PaymentStatus.Pending).ToListAsync(ct))
        {
            var amt = money ? $"₹{p.Amount:N0}" : "A payment";
            var title = p.Status switch { PaymentStatus.Succeeded => $"{amt} received ({p.Method})", PaymentStatus.Failed => $"{amt} payment failed ({p.Method})", PaymentStatus.Refunded => $"{amt} refunded", _ => "Payment" };
            ev.Add((p.CompletedAtUtc ?? p.CreatedAtUtc, "payment", title, p.Status == PaymentStatus.Failed ? p.FailureReason : null, null));
        }
        var visits = await db.VisitTasks.AsNoTracking().Where(v => v.OrderId == id).Select(v => new { v.Id, v.CreatedAtUtc, v.ScheduledStartUtc, Tailor = v.AssistantTailor!.FullName, v.AssignedByUserId }).ToListAsync(ct);
        foreach (var v in visits) ev.Add((v.CreatedAtUtc, "visit", $"Field visit assigned to {v.Tailor}", $"Scheduled for {Ist.ToIst(v.ScheduledStartUtc):d MMM, h:mm tt} IST", v.AssignedByUserId));
        var vids = visits.Select(v => v.Id).ToList();
        foreach (var h in await db.VisitStatusHistory.AsNoTracking().Where(h => vids.Contains(h.VisitTaskId)).ToListAsync(ct))
            if (h.Status != VisitStatus.Assigned) ev.Add((h.CreatedAtUtc, "visit", $"Visit {h.Status.ToString().ToLowerInvariant()}", h.Note, h.ChangedByUserId));
        foreach (var t in await db.ProductionTasks.AsNoTracking().Where(t => t.OrderItem!.OrderId == id).Select(t => new { t.CreatedAtUtc, t.CompletedAtUtc, Garment = t.OrderItem!.Garment!.Name, Tailor = db.Users.Where(u => u.Id == t.ProductionTailorId).Select(u => u.FullName).FirstOrDefault(), t.Stage }).ToListAsync(ct))
        {
            ev.Add((t.CreatedAtUtc, "production", $"{t.Garment} sent to production", t.Tailor is null ? null : $"Assigned to {t.Tailor}", null));
            if (t.CompletedAtUtc != null) ev.Add((t.CompletedAtUtc.Value, "production", $"{t.Garment} finished stitching", null, null));
        }
        foreach (var c in await db.QualityChecks.AsNoTracking().Where(c => db.ProductionTasks.Any(t => t.Id == c.ProductionTaskId && t.OrderItem!.OrderId == id)).ToListAsync(ct))
            ev.Add((c.CreatedAtUtc, "quality", c.Passed ? "Quality check passed" : "Quality check failed", c.Passed ? null : c.DefectNotes, c.CheckedByUserId));
        foreach (var h in await db.FabricHandovers.AsNoTracking().Where(h => h.OrderId == id).ToListAsync(ct))
        {
            ev.Add((h.CreatedAtUtc, "fabric", $"Fabric received (receipt {h.ReceiptNumber})", null, h.RecordedByUserId));
            if (h.CustomerAcknowledgedAtUtc != null) ev.Add((h.CustomerAcknowledgedAtUtc.Value, "fabric", "Customer acknowledged the fabric receipt", null, null));
        }
        foreach (var n in await db.OrderNotes.IgnoreQueryFilters().AsNoTracking().Where(n => n.OrderId == id).ToListAsync(ct)) ev.Add((n.CreatedAtUtc, "note", "Staff note added", null, n.AuthorUserId));
        var watched = new[] { "VerificationExceptionApproved", "OrderDueDateChanged", "OrderRushChanged", "PaymentRefunded" };
        foreach (var a in await db.AuditLogs.AsNoTracking().Where(a => a.EntityId == key && watched.Contains(a.Action)).ToListAsync(ct))
            ev.Add((a.CreatedAtUtc, "change", a.Action switch { "VerificationExceptionApproved" => "Verification exception approved", "OrderDueDateChanged" => "Promised date changed", "OrderRushChanged" => "Rush flag changed", _ => "Payment refunded" }, a.Reason, a.UserId));

        var uids = ev.Where(e => e.By != null).Select(e => e.By!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return ev.OrderByDescending(e => e.At).Select(e => new OrderEvent(e.At, e.Kind, e.Title, e.Detail, e.By != null ? names.GetValueOrDefault(e.By.Value) : null)).ToList();
    }
    private static string Human(string s) => Regex.Replace(s, "([a-z])([A-Z])", "$1 $2");

    // ============================================================ changes
    private static string Why(string? r) => string.IsNullOrWhiteSpace(r) || r.Trim().Length < 3 ? throw new AppException("Please say why you are making this change.") : r.Trim();

    public async Task SetDueDateAsync(Guid id, SetDueDateRequest r, CancellationToken ct)
    {
        Need(await MineAsync(ct), "orders.status"); var reason = Why(r.Reason);
        var o = await db.Orders.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        if (o.ConfirmedAtUtc == null || Closed.Contains(o.Status)) throw new AppException("A promised date can only be set on a confirmed order that is still open.");
        if (!DateTime.TryParseExact(r.Date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d)) throw new AppException("Choose a date.");
        var today = Ist.DateOf(DateTime.UtcNow);
        if (d.Date < today) throw new AppException("The promised date cannot be in the past.");
        if (d.Date > today.AddDays(365)) throw new AppException("Choose a date within a year.");
        var next = Ist.StartUtc(d.Date.AddDays(1)).AddMinutes(-1);   // end of that India day
        var old = o.PromisedAtUtc;
        if (old != null && Ist.DateOf(old.Value) == d.Date) throw new AppException("That is already the promised date.");
        o.PromisedAtUtc = next;
        db.AuditLogs.Add(new AuditLog { Action = "OrderDueDateChanged", EntityName = nameof(StitchingOrder), EntityId = id.ToString(), OldValues = old is null ? null : Ist.Day(old.Value), NewValues = Ist.Day(next), Reason = reason });
        await db.SaveChangesAsync(ct);
    }

    public async Task SetRushAsync(Guid id, SetRushRequest r, CancellationToken ct)
    {
        Need(await MineAsync(ct), "orders.status"); var reason = Why(r.Reason);
        var o = await db.Orders.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        if (Closed.Contains(o.Status)) throw new AppException("This order is closed.");
        if (o.IsRush == r.Rush) throw new AppException(r.Rush ? "This order is already marked as rush." : "This order is not marked as rush.");
        o.IsRush = r.Rush;
        db.AuditLogs.Add(new AuditLog { Action = "OrderRushChanged", EntityName = nameof(StitchingOrder), EntityId = id.ToString(), OldValues = (!r.Rush).ToString(), NewValues = r.Rush.ToString(), Reason = reason });
        await db.SaveChangesAsync(ct);
    }

    public async Task<OrderNoteDto> AddNoteAsync(Guid id, AddNoteRequest r, CancellationToken ct)
    {
        Need(await MineAsync(ct), "orders.notes");
        if (!await db.Orders.AnyAsync(o => o.Id == id, ct)) throw AppException.NotFound("Order");
        var text = (r.Text ?? "").Trim();
        if (text.Length is < 2 or > 1000) throw new AppException("A note must be 2–1000 characters.");
        var me = user.RequireUserId();
        var n = new OrderNote { OrderId = id, Text = text, AuthorUserId = me };
        db.OrderNotes.Add(n);
        await db.SaveChangesAsync(ct);
        return new OrderNoteDto(n.Id, n.Text, await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => u.FullName).FirstAsync(ct), n.CreatedAtUtc, true);
    }

    public async Task DeleteNoteAsync(Guid id, Guid noteId, CancellationToken ct)
    {
        var has = await MineAsync(ct); Need(has, "orders.notes");
        var n = await db.OrderNotes.FirstOrDefaultAsync(x => x.Id == noteId && x.OrderId == id, ct) ?? throw AppException.NotFound("Note");
        if (n.AuthorUserId != user.UserId && !has.Contains("orders.status")) throw AppException.Forbidden("You can remove your own notes.");
        n.IsDeleted = true;
        await db.SaveChangesAsync(ct);
    }

    // ============================================================ export
    public async Task<(string FileName, byte[] Content)> ExportAsync(OrderFilter f, CancellationToken ct)
    {
        var has = await MineAsync(ct); Need(has, "orders.export");
        var money = Money(has); var now = DateTime.UtcNow; var critical = await settings.GetAsync<int>("orders.ageing_critical_days", ct);
        var rows = await Sort(await FilterAsync(f, now, ct), f.Sort, money).Take(5000).ToListAsync(ct);
        static string Esc(string? v)
        {
            if (v is null) return "";
            if (Regex.IsMatch(v, @"^[=+\-@\t\r]")) v = "'" + v;
            return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
        }
        var sb = new StringBuilder("﻿");
        sb.Append("Order,Customer,Status,Fabric,Service,Items,Created,Promised,Rush,Flags").Append(money ? ",Total,Paid,Balance" : "").Append("\r\n");
        foreach (var r in rows)
        {
            sb.Append(string.Join(',', Esc(r.Number), Esc(r.Customer), Human(r.Status.ToString()), Human(r.Fabric.ToString()), Human(r.Service.ToString()), r.Items, Ist.Day(r.Created), r.Promised is { } p ? Ist.Day(p) : "", r.Rush ? "Yes" : "", Esc(string.Join("; ", FlagsOf(r, now, critical)))));
            if (money) sb.Append(',').Append(string.Join(',', r.Total.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), r.Paid.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), (r.Total - r.Paid).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
            sb.Append("\r\n");
        }
        db.AuditLogs.Add(new AuditLog { Action = "OrdersExported", EntityName = nameof(StitchingOrder), NewValues = $"{rows.Count} rows; filter: {JsonSerializer.Serialize(new { f.Q, f.Stage, f.Status, f.From, f.To, f.Flag })}" });
        await db.SaveChangesAsync(ct);
        return ($"orders-{Ist.Day(now)}.csv", Encoding.UTF8.GetBytes(sb.ToString()));
    }
}

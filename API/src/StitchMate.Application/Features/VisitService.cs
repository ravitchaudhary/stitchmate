using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record AssignVisitRequest(Guid OrderId, Guid AssistantTailorId, DateTime ScheduledStartUtc, DateTime ScheduledEndUtc);
public record VisitSummaryDto(Guid Id, Guid OrderId, string OrderNumber, string CustomerName, string? City, string? AddressLine, VisitStatus Status,
    DateTime ScheduledStartUtc, DateTime ScheduledEndUtc, string[] Garments, bool ExpectsFabricPickup, string? AssistantTailorName);
public record VisitItemDto(Guid OrderItemId, Guid GarmentId, string GarmentName, int Quantity, MeasurementVersionDto? Measurements, List<MeasurementFieldDto> Guide, string ItemNumber = "");
public record VisitDetailDto(VisitSummaryDto Summary, string CustomerPhone, string? AddressLine2, string? PostalCode, decimal? Latitude, decimal? Longitude,
    FabricSource FabricSource, string? VisitReport, string? FailureReason, List<VisitItemDto> Items, Guid? HandoverId, bool HandoverAcknowledged = false);
public record VisitStatusRequest(VisitStatus Status, string? Note, DateTime? OccurredAtUtc = null);
public record OfflinePackDto(DateTime ServerTimeUtc, List<VisitDetailDto> Visits);
public record HandoverItemInput(string Description, decimal Quantity, string Unit, string Condition, Guid? PhotoId);
public record HandoverRequest(List<HandoverItemInput> Items);
public record HandoverAckRequest(HandoverAckMethod Method, string? Otp);
public record HandoverReceiptDto(Guid Id, string ReceiptNumber, string OrderNumber, string CustomerName, DateTime RecordedAtUtc, string RecordedBy,
    bool Acknowledged, DateTime? AcknowledgedAtUtc, HandoverAckMethod? AckMethod, List<HandoverItemDto> Items);
public record HandoverItemDto(Guid Id, string Description, decimal Quantity, string Unit, string Condition, Guid? PhotoId, decimal? AcceptedQuantity, string? InspectionRemark);
public record InspectItem(Guid ItemId, decimal AcceptedQuantity, string? Remark);
public record TailorDto(Guid Id, string FullName, string? ServiceArea, int TodayVisits, int MaxDailyVisits, bool IsAvailable);


public class VisitService(IAppDbContext db, ICurrentUser user, MeasurementService measurements, CatalogService catalog, INotificationSender notifier, Notifier notify, ITokenService tokens, AttachmentService attachments, ISettings settings)
{
    private static readonly Dictionary<VisitStatus, VisitStatus[]> Transitions = new()
    {
        [VisitStatus.Assigned] = [VisitStatus.Accepted, VisitStatus.Rescheduled, VisitStatus.Failed],
        [VisitStatus.Accepted] = [VisitStatus.EnRoute, VisitStatus.Arrived, VisitStatus.Rescheduled, VisitStatus.Failed],
        [VisitStatus.EnRoute] = [VisitStatus.Arrived, VisitStatus.Rescheduled, VisitStatus.Failed],
        [VisitStatus.Arrived] = [VisitStatus.InProgress, VisitStatus.Failed],
        [VisitStatus.InProgress] = [VisitStatus.Completed, VisitStatus.Failed],
    };

    // ---------------- Admin ----------------
    public async Task<List<TailorDto>> AvailableTailorsAsync(DateTime day, CancellationToken ct)
    {
        var start = day.Date; var end = start.AddDays(1);
        var staff = await db.StaffProfiles.AsNoTracking().Include(s => s.User).Where(s => s.User!.Role == UserRole.AssistantTailor && s.User.IsActive).ToListAsync(ct);
        var counts = await db.VisitTasks.Where(v => v.ScheduledStartUtc >= start && v.ScheduledStartUtc < end && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled)
            .GroupBy(v => v.AssistantTailorId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
        return staff.Select(s => new TailorDto(s.UserId, s.User!.FullName, s.ServiceArea, counts.GetValueOrDefault(s.UserId), s.MaxDailyVisits, s.IsAvailable)).ToList();
    }

    public async Task<Guid> AssignAsync(AssignVisitRequest r, CancellationToken ct)
    {
        var adminId = user.RequireUserId();
        if (r.ScheduledEndUtc <= r.ScheduledStartUtc) throw new AppException("End time must be after start time.");
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == r.OrderId, ct) ?? throw AppException.NotFound("Order");
        if (order.Status < OrderStatus.Confirmed)
            throw new AppException("The customer has to pay before a field person can be assigned.", 409, "PAYMENT_REQUIRED");
        if (order.Status is not (OrderStatus.Confirmed or OrderStatus.FabricPending))
            throw new AppException($"Order in status {order.Status} cannot be assigned a visit.");
        var staff = await db.StaffProfiles.Include(s => s.User).FirstOrDefaultAsync(s => s.UserId == r.AssistantTailorId && s.User!.Role == UserRole.AssistantTailor && s.User.IsActive, ct)
                    ?? throw AppException.NotFound("Assistant tailor");
        if (!staff.IsAvailable) throw new AppException("This assistant tailor is marked unavailable.");
        var day = r.ScheduledStartUtc.Date;
        var load = await db.VisitTasks.CountAsync(v => v.AssistantTailorId == staff.UserId && v.ScheduledStartUtc >= day && v.ScheduledStartUtc < day.AddDays(1)
            && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled, ct);
        if (load >= staff.MaxDailyVisits) throw new AppException("Tailor has reached the maximum visits for that day.", 409);
        var overlap = await db.VisitTasks.AnyAsync(v => v.AssistantTailorId == staff.UserId && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled
            && v.Status != VisitStatus.Completed && v.ScheduledStartUtc < r.ScheduledEndUtc && v.ScheduledEndUtc > r.ScheduledStartUtc, ct);
        if (overlap) throw AppException.Conflict("Tailor already has a visit in that time window.");

        // Re-assignment closes previous open visit(s)
        var open = await db.VisitTasks.Where(v => v.OrderId == order.Id && v.Status != VisitStatus.Completed && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled).ToListAsync(ct);
        foreach (var o in open) { o.Status = VisitStatus.Rescheduled; o.History.Add(new VisitStatusHistory { Status = VisitStatus.Rescheduled, ChangedByUserId = adminId, Note = "Re-assigned" }); }

        var visit = new VisitTask
        {
            OrderId = order.Id, AssistantTailorId = staff.UserId, AddressId = order.AddressId,
            ScheduledStartUtc = r.ScheduledStartUtc, ScheduledEndUtc = r.ScheduledEndUtc, AssignedByUserId = adminId
        };
        visit.History.Add(new VisitStatusHistory { Status = VisitStatus.Assigned, ChangedByUserId = adminId });
        db.VisitTasks.Add(visit);
        db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = order.Id, Status = order.Status, ChangedByUserId = adminId, Note = "Field person assigned" });
        db.AuditLogs.Add(new AuditLog { UserId = adminId, UserRole = user.Role?.ToString(), Action = "VisitAssigned", EntityName = nameof(VisitTask), EntityId = visit.Id.ToString(), NewValues = $"tailor={staff.UserId}", CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
        var when = Notifier.When(r.ScheduledStartUtc);
        await notify.UserAsync(staff.UserId, "visit.assigned.tailor", new() { ["order"] = order.OrderNumber, ["when"] = when }, new() { ["visitId"] = visit.Id.ToString(), ["orderId"] = order.Id.ToString() });
        await notify.CustomerAsync(order.Id, "visit.scheduled.customer", new() { ["when"] = when });
        return visit.Id;
    }

    public async Task<List<VisitSummaryDto>> BoardAsync(VisitStatus? status, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var q = BaseQuery().AsQueryable();
        if (status != null) q = q.Where(v => v.Status == status);
        if (from != null) q = q.Where(v => v.ScheduledStartUtc >= from);
        if (to != null) q = q.Where(v => v.ScheduledStartUtc <= to);
        return await Project(q.OrderByDescending(v => v.ScheduledStartUtc).Take(300), ct);
    }

    // ---------------- Assistant Tailor ----------------
    /// <summary>Everything the field app needs to work without a connection: all open visits with customer, address and measurements.</summary>
    public async Task<OfflinePackDto> OfflinePackAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var max = await settings.GetAsync<int>("visits.offline_pack_max", ct);
        var ids = await db.VisitTasks.AsNoTracking()
            .Where(v => v.AssistantTailorId == uid && v.Status != VisitStatus.Completed && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled)
            .OrderBy(v => v.ScheduledStartUtc).Select(v => v.Id).Take(max).ToListAsync(ct);
        var list = new List<VisitDetailDto>();
        foreach (var id in ids) list.Add(await DetailAsync(id, ct));
        return new OfflinePackDto(DateTime.UtcNow, list);
    }

    public async Task<List<VisitSummaryDto>> MyAssignmentsAsync(VisitStatus? status, bool upcomingOnly, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var q = BaseQuery().Where(v => v.AssistantTailorId == uid);
        if (status != null) q = q.Where(v => v.Status == status);
        if (upcomingOnly) q = q.Where(v => v.Status != VisitStatus.Completed && v.Status != VisitStatus.Failed && v.Status != VisitStatus.Rescheduled);
        return await Project(q.OrderBy(v => v.ScheduledStartUtc), ct);
    }

    public async Task<VisitDetailDto> DetailAsync(Guid visitId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var v = await db.VisitTasks.AsNoTracking().Include(x => x.Address).Include(x => x.Order).ThenInclude(o => o!.Customer).ThenInclude(c => c!.User)
            .Include(x => x.Order).ThenInclude(o => o!.Items).ThenInclude(i => i.Garment)
            .Include(x => x.AssistantTailor)
            .FirstOrDefaultAsync(x => x.Id == visitId, ct) ?? throw AppException.NotFound("Visit");
        if (user.Role == UserRole.AssistantTailor && v.AssistantTailorId != uid) throw AppException.Forbidden("This visit is not assigned to you.");
        var items = new List<VisitItemDto>();
        var no = 0;
        foreach (var i in v.Order!.Items.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id))
        {
            no++;
            MeasurementVersionDto? m = null;
            if (i.MeasurementVersionId != null)
                m = await measurements.GetVersionAsync(i.MeasurementVersionId.Value, ct);
            var guide = await catalog.MeasurementFieldsAsync(i.GarmentId, ct);
            items.Add(new VisitItemDto(i.Id, i.GarmentId, i.Garment!.Name, i.Quantity, m, guide, $"{v.Order.OrderNumber}-{no}"));
        }
        var handoverRow = await db.FabricHandovers.Where(h => h.VisitTaskId == visitId).Select(h => new { h.Id, Ack = h.CustomerAcknowledgedAtUtc != null }).FirstOrDefaultAsync(ct);
        Guid? handover = handoverRow?.Id;
        var summary = ToSummary(v);
        return new VisitDetailDto(summary, v.Order.Customer!.User!.Phone, v.Address?.Line2, v.Address?.PostalCode, v.Address?.Latitude, v.Address?.Longitude,
            v.Order.FabricSource, v.VisitReport, v.FailureReason, items, handover, handoverRow?.Ack ?? false);
    }

    public async Task UpdateStatusAsync(Guid visitId, VisitStatusRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var v = await db.VisitTasks.Include(x => x.History).FirstOrDefaultAsync(x => x.Id == visitId, ct) ?? throw AppException.NotFound("Visit");
        if (v.AssistantTailorId != uid) throw new AppException("This visit is not assigned to you.", 403, "NOT_ASSIGNED");
        if (v.Status == r.Status) return; // already applied (e.g. a retried offline action)
        if (!Transitions.TryGetValue(v.Status, out var allowed) || !allowed.Contains(r.Status))
            throw new AppException($"Cannot move a visit from {v.Status} to {r.Status}.", 409, "INVALID_TRANSITION");
        if (r.Status is VisitStatus.Failed or VisitStatus.Rescheduled && string.IsNullOrWhiteSpace(r.Note))
            throw new AppException("A reason is required.");
        if (r.Status == VisitStatus.Completed) throw new AppException("Use the submit endpoint to complete a visit.");
        var when = Clock.Clamp(r.OccurredAtUtc, DateTime.UtcNow);
        var fresh = DateTime.UtcNow - when < TimeSpan.FromMinutes(10); // do not tell a customer "I have arrived" hours later
        v.Status = r.Status;
        if (r.Status == VisitStatus.Arrived) v.ArrivedAtUtc = when;
        if (r.Status is VisitStatus.Failed or VisitStatus.Rescheduled) v.FailureReason = r.Note;
        v.History.Add(new VisitStatusHistory { Status = r.Status, ChangedByUserId = uid, Note = r.Note, CreatedAtUtc = when });
        if (r.Status is VisitStatus.Failed or VisitStatus.Rescheduled)
        {
            var order = await db.Orders.FirstAsync(o => o.Id == v.OrderId, ct);
            db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = order.Id, Status = order.Status, ChangedByUserId = uid, Note = $"Visit {r.Status}: {r.Note}" });
        }
        await db.SaveChangesAsync(ct);

        if (r.Status == VisitStatus.EnRoute && fresh) await notify.CustomerAsync(v.OrderId, "visit.enroute.customer", null, v.Id.ToString());
        else if (r.Status == VisitStatus.Arrived && fresh) await notify.CustomerAsync(v.OrderId, "visit.arrived.customer", null, v.Id.ToString());
        else if (r.Status is VisitStatus.Failed or VisitStatus.Rescheduled)
        {
            var num = await db.Orders.Where(o => o.Id == v.OrderId).Select(o => o.OrderNumber).FirstAsync(ct);
            await notify.RolesAsync([UserRole.Admin, UserRole.OrderManager], r.Status == VisitStatus.Failed ? "visit.failed.office" : "visit.rescheduled.office", new() { ["order"] = num },
                new() { ["visitId"] = v.Id.ToString(), ["orderId"] = v.OrderId.ToString() });
        }
    }

    public async Task SubmitAsync(Guid visitId, string? report, DateTime? occurredAtUtc, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var v = await db.VisitTasks.Include(x => x.History).Include(x => x.Order).ThenInclude(o => o!.Items).FirstOrDefaultAsync(x => x.Id == visitId, ct)
                ?? throw AppException.NotFound("Visit");
        if (v.AssistantTailorId != uid) throw new AppException("This visit is not assigned to you.", 403, "NOT_ASSIGNED");
        if (v.Status == VisitStatus.Completed) return; // already submitted (retried offline action)
        if (v.Status is not (VisitStatus.Arrived or VisitStatus.InProgress)) throw new AppException("Visit must be in progress to submit.", 409, "INVALID_TRANSITION");

        foreach (var i in v.Order!.Items)
        {
            var ver = await db.MeasurementSetVersions.AsNoTracking().FirstAsync(x => x.Id == i.MeasurementVersionId, ct);
            if (ver.Source == MeasurementSource.CustomerEntered)
                throw new AppException("Verify measurements for every garment before submitting the visit.");
        }
        if (v.Order.FabricSource == FabricSource.CustomerProvided)
        {
            var h = await db.FabricHandovers.FirstOrDefaultAsync(x => x.VisitTaskId == v.Id, ct);
            if (h is null) throw new AppException("Record the customer's fabric pickup before submitting.");
            if (h.CustomerAcknowledgedAtUtc == null) throw new AppException("The customer has not acknowledged the fabric handover yet.");
        }
        var when = Clock.Clamp(occurredAtUtc, DateTime.UtcNow);
        v.Status = VisitStatus.Completed; v.CompletedAtUtc = when; v.VisitReport = report;
        v.History.Add(new VisitStatusHistory { Status = VisitStatus.Completed, ChangedByUserId = uid, Note = report, CreatedAtUtc = when });
        db.AuditLogs.Add(new AuditLog { UserId = uid, UserRole = user.Role?.ToString(), Action = "VisitSubmitted", EntityName = nameof(VisitTask), EntityId = v.Id.ToString(), CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Fabric handover ----------------
    public async Task<HandoverReceiptDto> RecordHandoverAsync(Guid visitId, HandoverRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var v = await db.VisitTasks.Include(x => x.Order).FirstOrDefaultAsync(x => x.Id == visitId, ct) ?? throw AppException.NotFound("Visit");
        if (v.AssistantTailorId != uid) throw AppException.Forbidden("This visit is not assigned to you.");
        if (v.Order!.FabricSource != FabricSource.CustomerProvided) throw new AppException("This order uses company fabric; no pickup is expected.");
        if (r.Items.Count == 0 || r.Items.Any(i => i.Quantity <= 0 || string.IsNullOrWhiteSpace(i.Description)))
            throw new AppException("Add at least one fabric item with description and quantity.");
        if (await db.FabricHandovers.AnyAsync(h => h.VisitTaskId == visitId, ct)) throw AppException.Conflict("A handover is already recorded for this visit.");

        await attachments.LinkAsync(r.Items.Where(i => i.PhotoId != null).Select(i => i.PhotoId!.Value), AttachmentKind.HandoverItem, v.OrderId, ct);
        var count = await db.FabricHandovers.CountAsync(ct) + 1;
        var h2 = new FabricHandover
        {
            VisitTaskId = visitId, OrderId = v.OrderId, RecordedByUserId = uid, ReceiptNumber = $"FH-{DateTime.UtcNow:yyyyMMdd}-{count:D5}",
            Items = r.Items.Select(i => new HandoverItem { Description = i.Description, Quantity = i.Quantity, Unit = i.Unit, Condition = i.Condition, PhotoId = i.PhotoId }).ToList()
        };
        db.FabricHandovers.Add(h2);
        await db.SaveChangesAsync(ct);
        await notify.CustomerAsync(v.OrderId, "fabric.receipt.customer", null, visitId.ToString());
        return await ReceiptAsync(h2.Id, ct);
    }

    /// <summary>Tailor requests an OTP, sent to the customer's phone. Customer reads it out to confirm handover.</summary>
    public async Task RequestHandoverOtpAsync(Guid handoverId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var h = await db.FabricHandovers.FirstOrDefaultAsync(x => x.Id == handoverId, ct) ?? throw AppException.NotFound("Handover");
        if (h.RecordedByUserId != uid) throw AppException.Forbidden();
        var phone = await db.Orders.Where(o => o.Id == h.OrderId).Select(o => o.Customer!.User!.Phone).FirstAsync(ct);
        var otp = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 999999).ToString();
        h.OtpHash = tokens.Hash(handoverId + otp); h.OtpExpiresUtc = DateTime.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync(ct);
        await notifier.SendOtpAsync(phone, otp, ct);
    }

    public async Task AcknowledgeHandoverAsync(Guid handoverId, HandoverAckRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var h = await db.FabricHandovers.FirstOrDefaultAsync(x => x.Id == handoverId, ct) ?? throw AppException.NotFound("Handover");
        if (h.CustomerAcknowledgedAtUtc != null) return;
        if (user.Role == UserRole.Customer)
        {
            var owns = await db.Orders.AnyAsync(o => o.Id == h.OrderId && o.Customer!.UserId == uid, ct);
            if (!owns) throw AppException.Forbidden();
            if (r.Method != HandoverAckMethod.InApp) throw new AppException("Customers confirm in-app.");
        }
        else if (user.Role == UserRole.AssistantTailor)
        {
            if (h.RecordedByUserId != uid) throw AppException.Forbidden();
            if (r.Method == HandoverAckMethod.Otp)
            {
                if (h.OtpHash == null || h.OtpExpiresUtc < DateTime.UtcNow || r.Otp is null || tokens.Hash(handoverId + r.Otp) != h.OtpHash)
                    throw new AppException("Invalid or expired OTP.");
            }
            else if (r.Method != HandoverAckMethod.Signature) throw new AppException("Unsupported acknowledgement method.");
        }
        else throw AppException.Forbidden();
        h.AckMethod = r.Method; h.CustomerAcknowledgedAtUtc = DateTime.UtcNow; h.OtpHash = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<HandoverReceiptDto> ReceiptAsync(Guid handoverId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var h = await db.FabricHandovers.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == handoverId, ct) ?? throw AppException.NotFound("Handover");
        var order = await db.Orders.AsNoTracking().Include(o => o.Customer).ThenInclude(c => c!.User).FirstAsync(o => o.Id == h.OrderId, ct);
        if (user.Role == UserRole.DeliveryAgent) throw AppException.Forbidden();
        if (user.Role == UserRole.Customer && order.Customer!.UserId != uid) throw AppException.Forbidden();
        if (user.Role == UserRole.AssistantTailor && h.RecordedByUserId != uid) throw AppException.Forbidden();
        var by = await db.Users.AsNoTracking().Where(u => u.Id == h.RecordedByUserId).Select(u => u.FullName).FirstAsync(ct);
        return new HandoverReceiptDto(h.Id, h.ReceiptNumber, order.OrderNumber, order.Customer!.User!.FullName, h.CreatedAtUtc, by,
            h.CustomerAcknowledgedAtUtc != null, h.CustomerAcknowledgedAtUtc, h.AckMethod,
            h.Items.Select(i => new HandoverItemDto(i.Id, i.Description, i.Quantity, i.Unit, i.Condition, i.PhotoId, i.AcceptedQuantity, i.InspectionRemark)).ToList());
    }

    public async Task<List<HandoverReceiptDto>> HandoversForOrderAsync(Guid orderId, CancellationToken ct)
    {
        if (user.Role == UserRole.DeliveryAgent) throw AppException.Forbidden();
        var ids = await db.FabricHandovers.Where(h => h.OrderId == orderId).Select(h => h.Id).ToListAsync(ct);
        var list = new List<HandoverReceiptDto>();
        foreach (var id in ids) list.Add(await ReceiptAsync(id, ct));
        return list;
    }

    public async Task InspectAsync(Guid handoverId, List<InspectItem> items, CancellationToken ct)
    {
        var h = await db.FabricHandovers.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == handoverId, ct) ?? throw AppException.NotFound("Handover");
        foreach (var i in items)
        {
            var it = h.Items.FirstOrDefault(x => x.Id == i.ItemId) ?? throw AppException.NotFound("Handover item");
            it.AcceptedQuantity = i.AcceptedQuantity; it.InspectionRemark = i.Remark;
        }
        h.InspectionNote = $"Inspected by {user.UserId} at {DateTime.UtcNow:u}";
        db.AuditLogs.Add(new AuditLog { UserId = user.UserId, UserRole = user.Role?.ToString(), Action = "FabricInspected", EntityName = nameof(FabricHandover), EntityId = h.Id.ToString(), CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
    }

    // ---------------- helpers ----------------
    private IQueryable<VisitTask> BaseQuery() => db.VisitTasks.AsNoTracking().Include(v => v.Address).Include(v => v.AssistantTailor)
        .Include(v => v.Order).ThenInclude(o => o!.Customer).ThenInclude(c => c!.User)
        .Include(v => v.Order).ThenInclude(o => o!.Items).ThenInclude(i => i.Garment);

    private async Task<List<VisitSummaryDto>> Project(IQueryable<VisitTask> q, CancellationToken ct) => (await q.ToListAsync(ct)).Select(ToSummary).ToList();

    private static VisitSummaryDto ToSummary(VisitTask v) => new(v.Id, v.OrderId, v.Order!.OrderNumber, v.Order.Customer!.User!.FullName, v.Address?.City,
        v.Address?.Line1, v.Status, v.ScheduledStartUtc, v.ScheduledEndUtc, v.Order.Items.Select(i => i.Garment!.Name).ToArray(),
        v.Order.FabricSource == FabricSource.CustomerProvided, v.AssistantTailor?.FullName);
}

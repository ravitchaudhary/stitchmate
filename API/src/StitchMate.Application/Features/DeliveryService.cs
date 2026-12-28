using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record DeliveryItemDto(string Garment, int Quantity);
public record DeliveryTaskDto(Guid Id, Guid OrderId, string OrderNumber, string Status, DateTime ScheduledUtc, string CustomerName, string CustomerPhone, string Address, string? PostalCode,
    List<DeliveryItemDto> Items, decimal BalanceToCollect, decimal CashCollected, string? CollectedMethod, string? Note, string? ReceivedBy, string? FailureReason, DateTime? CompletedAtUtc);
public record DeliverRequest(string Code, string ReceivedBy, decimal CollectedAmount, PaymentMethod? Method, Guid? PhotoId);
public record AssignDeliveryRequest(Guid OrderId, Guid AgentId, string Date, string? Note);
public record DeliveryAgentDto(Guid Id, string FullName, string Phone, int Open);
public record ReadyOrderDto(Guid OrderId, string OrderNumber, string Customer, string Phone, string? Address, decimal Balance, DateTime ReadySinceUtc, string FulfilmentType);
public record DeliveryRowDto(Guid Id, Guid OrderId, string OrderNumber, string Customer, string Agent, string Status, DateTime ScheduledUtc, decimal CashCollected, string? FailureReason, string? ReceivedBy, DateTime? CompletedAtUtc, string? Code);
public record DeliveryBoard(List<ReadyOrderDto> Ready, List<DeliveryRowDto> Deliveries);
public record CustomerDeliveryDto(string Status, DateTime ScheduledUtc, string AgentName, string AgentPhone, string? Code, decimal BalanceDue);

/// <summary>
/// Doorstep delivery of finished orders. A delivery agent sees only the parcels assigned to them; handing over needs the code shown
/// to the customer, and any balance must be collected in full before the parcel is released.
/// </summary>
public class DeliveryService(IAppDbContext db, ICurrentUser user, OrderService orders, AttachmentService attachments, Notifier notify, IDeliveryCode codes)
{
    private const int MaxCodeAttempts = 5;
    private static readonly DeliveryStatus[] Open = [DeliveryStatus.Assigned, DeliveryStatus.OutForDelivery];

    private static string AddressLine(CustomerAddress? a) => a == null ? "" : string.Join(", ", new[] { a.Line1, a.Line2, a.City, a.State }.Where(x => !string.IsNullOrWhiteSpace(x)));

    // ============================================================ delivery agent
    private IQueryable<DeliveryTask> Mine()
    {
        var uid = user.RequireUserId();
        return db.DeliveryTasks.Where(t => t.AgentId == uid && t.Status != DeliveryStatus.Cancelled);
    }

    private async Task<List<DeliveryTaskDto>> ProjectAsync(IQueryable<DeliveryTask> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Include(t => t.Address).Include(t => t.Order).ThenInclude(o => o!.Customer).ThenInclude(c => c!.User)
            .Include(t => t.Order).ThenInclude(o => o!.Items).ThenInclude(i => i.Garment).ToListAsync(ct);
        return rows.Select(t => new DeliveryTaskDto(t.Id, t.OrderId, t.Order!.OrderNumber, t.Status.ToString(), t.ScheduledUtc, t.Order.Customer!.User!.FullName, t.Order.Customer.User.Phone,
            AddressLine(t.Address), t.Address?.PostalCode, t.Order.Items.Select(i => new DeliveryItemDto(i.Garment!.Name, i.Quantity)).ToList(),
            Open.Contains(t.Status) ? Math.Max(0, t.Order.TotalAmount - t.Order.AmountPaid) : 0, t.CashCollected, t.CollectedMethod?.ToString(), t.Note, t.ReceivedBy, t.FailureReason, t.CompletedAtUtc)).ToList();
    }

    public async Task<List<DeliveryTaskDto>> MyTasksAsync(bool history, CancellationToken ct)
    {
        var q = history ? Mine().Where(t => t.Status == DeliveryStatus.Delivered || t.Status == DeliveryStatus.Failed).OrderByDescending(t => t.CompletedAtUtc).Take(50)
                        : Mine().Where(t => t.Status == DeliveryStatus.Assigned || t.Status == DeliveryStatus.OutForDelivery).OrderBy(t => t.ScheduledUtc).Take(100);
        return await ProjectAsync(q, ct);
    }

    public async Task<DeliveryTaskDto> MyTaskAsync(Guid id, CancellationToken ct) =>
        (await ProjectAsync(Mine().Where(t => t.Id == id), ct)).FirstOrDefault() ?? throw AppException.NotFound("Delivery");

    private async Task<DeliveryTask> LoadMineAsync(Guid id, CancellationToken ct) =>
        await Mine().Include(t => t.Order).ThenInclude(o => o!.Items).FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw AppException.NotFound("Delivery");

    /// <summary>The agent has collected the parcel from the shop and is on the way.</summary>
    public async Task<DeliveryTaskDto> StartAsync(Guid id, CancellationToken ct)
    {
        var t = await LoadMineAsync(id, ct);
        if (t.Status == DeliveryStatus.OutForDelivery) return await MyTaskAsync(id, ct);
        if (t.Status != DeliveryStatus.Assigned) throw new AppException("This delivery is already closed.", 409);
        var o = t.Order!;
        if (o.Status is not (OrderStatus.ReadyForCollection or OrderStatus.OutForDelivery)) throw new AppException("This order is not ready to leave the shop.", 409);
        t.Status = DeliveryStatus.OutForDelivery; t.StartedAtUtc = DateTime.UtcNow;
        if (o.Status == OrderStatus.ReadyForCollection) await orders.ApplyDeliveryStatusAsync(o, OrderStatus.OutForDelivery, "Picked up for delivery", ct);
        else await db.SaveChangesAsync(ct);
        return await MyTaskAsync(id, ct);
    }

    public async Task<DeliveryTaskDto> DeliverAsync(Guid id, DeliverRequest r, CancellationToken ct)
    {
        var t = await LoadMineAsync(id, ct);
        if (t.Status == DeliveryStatus.Delivered) return await MyTaskAsync(id, ct);   // a retried request
        if (t.Status != DeliveryStatus.OutForDelivery) throw new AppException("Start the delivery before handing over.", 409);
        var o = t.Order!;
        if (o.Status != OrderStatus.OutForDelivery) throw new AppException("This order is no longer out for delivery. Please call the shop.", 409);

        if (t.CodeAttempts >= MaxCodeAttempts) throw new AppException("Too many wrong codes. Ask the shop to assign this delivery again.", 423);
        if ((r.Code ?? "").Trim() != codes.For(t.Id))
        {
            t.CodeAttempts++;
            await db.SaveChangesAsync(ct);
            throw new AppException($"That code is not correct. {Math.Max(0, MaxCodeAttempts - t.CodeAttempts)} attempt(s) left.", 422);
        }
        var receivedBy = (r.ReceivedBy ?? "").Trim();
        if (receivedBy.Length is < 2 or > 80) throw new AppException("Enter the name of the person who received the parcel.");
        var balance = Math.Max(0, o.TotalAmount - o.AmountPaid);
        if (balance > 0 && r.CollectedAmount != balance) throw new AppException($"Collect the full balance of ₹{balance:0.##} before handing over.", 422);
        if (balance == 0 && r.CollectedAmount != 0) throw new AppException("Nothing is due on this order; do not collect money.", 422);
        if (balance > 0 && r.Method is not (PaymentMethod.Cash or PaymentMethod.Upi or PaymentMethod.Card)) throw new AppException("Choose how the balance was paid.");
        if (r.PhotoId != null) await attachments.LinkAsync([r.PhotoId.Value], AttachmentKind.DeliveryProof, o.Id, ct);

        if (balance > 0)
        {
            db.Payments.Add(new PaymentTransaction { OrderId = o.Id, Amount = balance, Method = r.Method!.Value, Status = PaymentStatus.Succeeded, IdempotencyKey = $"delivery-{t.Id:N}", CompletedAtUtc = DateTime.UtcNow });
            o.AmountPaid += balance;
        }
        t.Status = DeliveryStatus.Delivered; t.CompletedAtUtc = DateTime.UtcNow; t.ReceivedBy = receivedBy; t.CashCollected = balance; t.CollectedMethod = balance > 0 ? r.Method : null; t.ProofPhotoId = r.PhotoId;
        db.AuditLogs.Add(new AuditLog { Action = "ParcelDelivered", EntityName = nameof(DeliveryTask), EntityId = t.Id.ToString(), NewValues = $"{o.OrderNumber}; received by {receivedBy}; collected {balance:0.##}" });
        await orders.ApplyDeliveryStatusAsync(o, OrderStatus.Delivered, $"Delivered to {receivedBy}", ct);
        return await MyTaskAsync(id, ct);
    }

    public async Task<DeliveryTaskDto> FailAsync(Guid id, ReasonRequest r, CancellationToken ct)
    {
        var reason = (r.Reason ?? "").Trim();
        if (reason.Length is < 3 or > 300) throw new AppException("Say why the parcel could not be delivered.");
        var t = await LoadMineAsync(id, ct);
        if (t.Status == DeliveryStatus.Failed) return await MyTaskAsync(id, ct);
        if (!Open.Contains(t.Status)) throw new AppException("This delivery is already closed.", 409);
        var o = t.Order!;
        t.Status = DeliveryStatus.Failed; t.CompletedAtUtc = DateTime.UtcNow; t.FailureReason = reason;
        if (o.Status == OrderStatus.OutForDelivery) await orders.ApplyDeliveryStatusAsync(o, OrderStatus.ReadyForCollection, $"Delivery failed: {reason}", ct, notifyCustomer: false);
        else await db.SaveChangesAsync(ct);
        await notify.RolesAsync([UserRole.Admin, UserRole.OrderManager], "delivery.failed.office", new() { ["order"] = o.OrderNumber, ["reason"] = reason }, new() { ["orderId"] = o.Id.ToString() });
        return await MyTaskAsync(id, ct);
    }

    // ============================================================ admin
    public async Task<DeliveryBoard> BoardAsync(bool canAssign, CancellationToken ct)
    {
        var openOrderIds = db.DeliveryTasks.Where(t => t.Status == DeliveryStatus.Assigned || t.Status == DeliveryStatus.OutForDelivery).Select(t => t.OrderId);
        var ready = await db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.ReadyForCollection && !openOrderIds.Contains(o.Id))
            .Select(o => new
            {
                o.Id, o.OrderNumber, Name = o.Customer!.User!.FullName, o.Customer.User.Phone, o.AddressId, o.CustomerProfileId, o.TotalAmount, o.AmountPaid, o.FulfilmentType, o.CreatedAtUtc,
                Since = db.OrderStatusHistory.Where(h => h.OrderId == o.Id && h.Status == OrderStatus.ReadyForCollection).Max(h => (DateTime?)h.CreatedAtUtc),
            }).ToListAsync(ct);
        var custIds = ready.Select(x => x.CustomerProfileId).Distinct().ToList();
        var addresses = await db.CustomerAddresses.AsNoTracking().Where(a => custIds.Contains(a.CustomerProfileId)).ToListAsync(ct);
        CustomerAddress? Pick(Guid customer, Guid? chosen) => addresses.FirstOrDefault(a => a.Id == chosen) ?? addresses.Where(a => a.CustomerProfileId == customer).OrderByDescending(a => a.IsDefault).FirstOrDefault();

        var since = DateTime.UtcNow.AddDays(-14);
        var tasks = await db.DeliveryTasks.AsNoTracking().Where(t => t.Status == DeliveryStatus.Assigned || t.Status == DeliveryStatus.OutForDelivery || t.CreatedAtUtc >= since)
            .OrderByDescending(t => t.CreatedAtUtc).Take(200)
            .Select(t => new { t, t.Order!.OrderNumber, Customer = t.Order.Customer!.User!.FullName, Agent = t.Agent!.FullName }).ToListAsync(ct);

        return new DeliveryBoard(
            ready.OrderBy(x => x.Since ?? x.CreatedAtUtc).Select(x => new ReadyOrderDto(x.Id, x.OrderNumber, x.Name, x.Phone, Pick(x.CustomerProfileId, x.AddressId) is { } a ? AddressLine(a) : null,
                Math.Max(0, x.TotalAmount - x.AmountPaid), x.Since ?? x.CreatedAtUtc, x.FulfilmentType.ToString())).ToList(),
            tasks.Select(x => new DeliveryRowDto(x.t.Id, x.t.OrderId, x.OrderNumber, x.Customer, x.Agent, x.t.Status.ToString(), x.t.ScheduledUtc, x.t.CashCollected, x.t.FailureReason, x.t.ReceivedBy, x.t.CompletedAtUtc,
                // staff who assign deliveries can read the code to a customer who cannot see it in the app
                canAssign && Open.Contains(x.t.Status) ? codes.For(x.t.Id) : null)).ToList());
    }

    public async Task<List<DeliveryAgentDto>> AgentsAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Role == UserRole.DeliveryAgent && u.IsActive).OrderBy(u => u.FullName)
            .Select(u => new DeliveryAgentDto(u.Id, u.FullName, u.Phone, db.DeliveryTasks.Count(t => t.AgentId == u.Id && (t.Status == DeliveryStatus.Assigned || t.Status == DeliveryStatus.OutForDelivery)))).ToListAsync(ct);

    public async Task<Guid> AssignAsync(AssignDeliveryRequest r, CancellationToken ct)
    {
        var o = await db.Orders.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == r.OrderId, ct) ?? throw AppException.NotFound("Order");
        if (o.Status != OrderStatus.ReadyForCollection) throw new AppException("Only orders that are ready can be sent for delivery.", 409);
        if (!await db.Users.AnyAsync(u => u.Id == r.AgentId && u.Role == UserRole.DeliveryAgent && u.IsActive, ct)) throw AppException.NotFound("Delivery person");
        if (await db.DeliveryTasks.AnyAsync(t => t.OrderId == o.Id && (t.Status == DeliveryStatus.Assigned || t.Status == DeliveryStatus.OutForDelivery), ct)) throw AppException.Conflict("This order already has a delivery in progress.");
        if (!DateTime.TryParseExact(r.Date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var date)) throw new AppException("Choose a delivery date.");
        var today = Ist.DateOf(DateTime.UtcNow);
        if (date < today || date > today.AddDays(30)) throw new AppException("Choose a date from today up to 30 days ahead.");
        var note = r.Note?.Trim();
        if (note is { Length: > 300 }) throw new AppException("Keep the note under 300 characters.");

        var address = o.AddressId != null ? await db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == o.AddressId, ct) : null;
        address ??= await db.CustomerAddresses.Where(a => a.CustomerProfileId == o.CustomerProfileId).OrderByDescending(a => a.IsDefault).FirstOrDefaultAsync(ct);
        if (address == null) throw new AppException("The customer has no saved address. Ask them to add one first.", 422);

        var task = new DeliveryTask { OrderId = o.Id, AgentId = r.AgentId, AddressId = address.Id, ScheduledUtc = Ist.StartUtc(date).AddHours(12), AssignedByUserId = user.RequireUserId(), Note = string.IsNullOrEmpty(note) ? null : note };
        db.DeliveryTasks.Add(task);
        db.AuditLogs.Add(new AuditLog { Action = "DeliveryAssigned", EntityName = nameof(DeliveryTask), EntityId = task.Id.ToString(), NewValues = o.OrderNumber });
        await db.SaveChangesAsync(ct);
        await notify.UserAsync(r.AgentId, "delivery.assigned.agent", new() { ["order"] = o.OrderNumber, ["when"] = date.ToString("d MMM") }, new() { ["deliveryId"] = task.Id.ToString() });
        return task.Id;
    }

    public async Task CancelAsync(Guid id, ReasonRequest r, CancellationToken ct)
    {
        var reason = (r.Reason ?? "").Trim();
        if (reason.Length < 3) throw new AppException("Say why you are cancelling this delivery.");
        var t = await db.DeliveryTasks.Include(x => x.Order).ThenInclude(o => o!.Items).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Delivery");
        if (!Open.Contains(t.Status)) throw new AppException("This delivery is already closed.", 409);
        t.Status = DeliveryStatus.Cancelled; t.CompletedAtUtc = DateTime.UtcNow; t.FailureReason = reason;
        db.AuditLogs.Add(new AuditLog { Action = "DeliveryCancelled", EntityName = nameof(DeliveryTask), EntityId = t.Id.ToString(), Reason = reason });
        if (t.Order!.Status == OrderStatus.OutForDelivery) await orders.ApplyDeliveryStatusAsync(t.Order, OrderStatus.ReadyForCollection, $"Delivery cancelled: {reason}", ct, notifyCustomer: false);
        else await db.SaveChangesAsync(ct);
    }

    // ============================================================ customer
    public async Task<CustomerDeliveryDto?> ForCustomerAsync(Guid orderId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var o = await db.Orders.AsNoTracking().Where(x => x.Id == orderId && x.Customer!.UserId == uid).Select(x => new { x.TotalAmount, x.AmountPaid }).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Order");
        var t = await db.DeliveryTasks.AsNoTracking().Where(x => x.OrderId == orderId && x.Status != DeliveryStatus.Cancelled).OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new { x.Id, x.Status, x.ScheduledUtc, Name = x.Agent!.FullName, x.Agent.Phone }).FirstOrDefaultAsync(ct);
        if (t == null || t.Status == DeliveryStatus.Failed) return null;
        var open = Open.Contains(t.Status);
        return new CustomerDeliveryDto(t.Status.ToString(), t.ScheduledUtc, t.Name, open ? t.Phone : "", open ? codes.For(t.Id) : null, Math.Max(0, o.TotalAmount - o.AmountPaid));
    }
}

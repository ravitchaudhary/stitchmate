using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record OrderItemInput(Guid GarmentId, Guid MeasurementSetId, Guid? FabricVariantId, decimal? CustomerFabricWidthInches, List<Guid>? DesignOptionIds, int Quantity, string? Notes, Guid? MeasurementVersionId = null);
public record CreateOrderRequest(FabricSource FabricSource, FulfilmentType FulfilmentType, Guid? AddressId, DateTime? PreferredSlotStartUtc, List<OrderItemInput> Items);
public record OrderItemDto(Guid Id, Guid GarmentId, string GarmentName, int Quantity, Guid MeasurementSetId, Guid? MeasurementVersionId, MeasurementVersionStatus? MeasurementStatus, string? FabricName,
    decimal FabricMeters, decimal FabricPrice, decimal StitchingPrice, decimal DesignPrice, decimal LineTotal, string? Notes, string? FabricBrand = null, string ItemNumber = "", bool HasMeasurements = true);
public record OrderSummaryDto(Guid Id, string OrderNumber, string CustomerName, OrderStatus Status, FabricSource FabricSource, FulfilmentType FulfilmentType,
    decimal TotalAmount, decimal AmountPaid, QuotationStatus QuotationStatus, DateTime CreatedAtUtc, int ItemCount);
public record StatusHistoryDto(OrderStatus Status, DateTime AtUtc, string? Note);
public record OrderDetailDto(OrderSummaryDto Summary, decimal Subtotal, decimal ServiceCharge, decimal TaxAmount, decimal DiscountAmount, bool VerificationExceptionApproved,
    string? CancellationReason, string? HoldReason, List<OrderItemDto> Items, List<StatusHistoryDto> History, bool IsProvisionalPricing, string? AddressText, decimal DepositPercent = 0, decimal DepositAmount = 0, decimal DiscountPercent = 0);
public record PayRequest(decimal Amount, PaymentMethod Method, string IdempotencyKey);
public record InitiatePaymentRequest(decimal Amount, string IdempotencyKey);
public record CheckoutDto(Guid PaymentId, string Provider, string KeyId, string GatewayOrderId, long AmountMinor, string Currency, bool IsMock);
public record PaymentStatusDto(Guid PaymentId, PaymentStatus Status, decimal Amount, string? FailureReason);
public record PaymentDto(Guid Id, decimal Amount, PaymentMethod Method, PaymentStatus Status, DateTime CreatedAtUtc);
public record ReasonRequest(string Reason);
public record SetStatusRequest(OrderStatus Status, string? Note);
public record AssignProductionRequest(Guid OrderItemId, Guid ProductionTailorId, DateTime? DueDateUtc, string? Instructions);
public record ProductionTaskDto(Guid Id, Guid OrderItemId, Guid OrderId, string OrderNumber, string GarmentName, ProductionStage Stage, string TailorName, DateTime? DueDateUtc, string? Instructions, Guid? MeasurementVersionId, decimal EstimatedFabricMeters = 0, bool CuttingStarted = false, decimal? ActualFabricMeters = null);
public record CompleteTaskRequest(decimal? ActualFabricMeters);
public record QualityRequest(bool Passed, string? ChecklistJson, string? DefectNotes, List<Guid>? PhotoIds = null);

public class OrderService(IAppDbContext db, ICurrentUser user, CalculationService calc, INotificationSender notifier, Notifier notify, IPaymentGateway gateway, AttachmentService attachments, ISettings settings, IEmailSender email)
{

    // ---------------- Customer ----------------
    public async Task<OrderDetailDto> CreateAsync(CreateOrderRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        if (await email.RequireVerifiedAsync(ct) && !await db.Users.AnyAsync(u => u.Id == uid && u.EmailVerified, ct)) throw new AppException("Please verify your email address before placing an order.", 403, "EMAIL_NOT_VERIFIED");
        if (r.FabricSource == FabricSource.CompanyProvided && !await settings.GetAsync<bool>("fabric.company_enabled", ct))
            throw new AppException("Company fabric is not available yet. Please choose to provide your own fabric.", 422);
        if (r.Items.Count == 0) throw new AppException("Add at least one garment.");
        var customer = await db.CustomerProfiles.FirstOrDefaultAsync(c => c.UserId == uid, ct) ?? throw AppException.NotFound("Customer profile");
        if (!customer.MeasurementConsentGiven) throw new AppException("Please accept the measurement data consent before placing an order.", 422);
        if (r.FulfilmentType == FulfilmentType.HomeService)
        {
            if (r.AddressId == null) throw new AppException("An address is required for home service.");
            var address = await db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == r.AddressId && a.CustomerProfileId == customer.Id, ct) ?? throw AppException.Forbidden("Invalid address.");
            // Home service only where the shop has a service area covering the pincode.
            var area = await ServiceCoverage.FindAsync(db, address.PostalCode, ct) ?? throw new AppException(ServiceCoverage.NotServedMessage(address.PostalCode), 422, "PINCODE_NOT_SERVED");
            address.ServiceAreaId = area.Id;
        }

        var order = new StitchingOrder
        {
            OrderNumber = await NextOrderNumberAsync(ct), CustomerProfileId = customer.Id, FabricSource = r.FabricSource, FulfilmentType = r.FulfilmentType,
            AddressId = r.AddressId, PreferredSlotStartUtc = r.PreferredSlotStartUtc, Status = OrderStatus.VerificationPending
        };
        foreach (var i in r.Items)
        {
            if (i.Quantity is < 1 or > 50) throw new AppException("Invalid quantity.");
            var set = await db.MeasurementSets.Include(s => s.MeasurementProfile).FirstOrDefaultAsync(s => s.Id == i.MeasurementSetId && s.GarmentId == i.GarmentId, ct)
                      ?? throw new AppException("Submit measurements for each garment before ordering.");
            if (set.MeasurementProfile!.CustomerProfileId != customer.Id) throw AppException.Forbidden();
            // Each garment keeps the exact version it was entered as (two shirts can have different measurements in one order).
            var latest = i.MeasurementVersionId != null
                ? await db.MeasurementSetVersions.FirstOrDefaultAsync(v => v.Id == i.MeasurementVersionId && v.MeasurementSetId == set.Id, ct) ?? throw new AppException("Measurements for a garment were not found. Please add it again.")
                : await db.MeasurementSetVersions.Where(v => v.MeasurementSetId == set.Id).OrderByDescending(v => v.VersionNumber).FirstAsync(ct);
            if (r.FabricSource == FabricSource.CompanyProvided && i.FabricVariantId == null) throw new AppException("Select a fabric for each garment.");
            if (r.FabricSource == FabricSource.CompanyProvided && !await db.FabricVariants.AnyAsync(f => f.Id == i.FabricVariantId && f.IsActive && (f.BrandId == null || f.Brand!.IsActive), ct)) throw new AppException("This fabric is no longer available. Please choose another.", 422);
            order.Items.Add(new StitchingOrderItem
            {
                CreatedAtUtc = DateTime.UtcNow.AddMilliseconds(order.Items.Count), // keeps item numbers in the order the customer added them
                GarmentId = i.GarmentId, MeasurementSetId = set.Id, MeasurementVersionId = latest.Id,
                FabricVariantId = r.FabricSource == FabricSource.CompanyProvided ? i.FabricVariantId : null,
                DesignOptionIds = i.DesignOptionIds is { Count: > 0 } ? JsonSerializer.Serialize(i.DesignOptionIds) : null, Quantity = i.Quantity, Notes = i.Notes
            });
        }
        order.History.Add(new OrderStatusHistory { Status = order.Status, ChangedByUserId = uid, Note = "Order requested" });
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);

        // Provisional (clearly labelled) estimate – never final pricing.
        foreach (var it in order.Items)
        {
            var inp = r.Items[order.Items.IndexOf(it)];
            try
            {
                var est = await calc.EstimateAsync(new EstimateRequest(it.GarmentId, it.MeasurementVersionId, it.FabricVariantId, inp.CustomerFabricWidthInches, null, inp.DesignOptionIds, it.Quantity), true, it.Id, ct);
                it.FabricMeters = est.TotalMeters;
            }
            catch (AppException) { /* no rule yet: manual review later */ }
        }
        await db.SaveChangesAsync(ct);
        // The price does not depend on the field visit, so the customer can pay straight away.
        await PriceAsync(order.Id, "Order placed - awaiting payment", ct);
        return await DetailAsync(order.Id, ct);
    }

    public async Task<List<OrderSummaryDto>> MyOrdersAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        return await SummaryQuery(db.Orders.AsNoTracking().Where(o => o.Customer!.UserId == uid).OrderByDescending(o => o.CreatedAtUtc)).ToListAsync(ct);
    }

    public async Task<PagedResult<OrderSummaryDto>> SearchAsync(OrderStatus? status, string? q, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 5, 100);
        var query = db.Orders.AsNoTracking().AsQueryable();
        if (status != null) query = query.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(o => o.OrderNumber.Contains(q) || o.Customer!.User!.FullName.Contains(q));
        var total = await query.CountAsync(ct);
        var items = await SummaryQuery(query.OrderByDescending(o => o.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(ct);
        return new PagedResult<OrderSummaryDto>(items, total, page, pageSize);
    }

    public async Task<OrderDetailDto> DetailAsync(Guid id, CancellationToken ct)
    {
        var o = await LoadForReadAsync(id, ct);
        var items = new List<OrderItemDto>();
        var anyProvisional = false;
        var no = 0;
        foreach (var i in o.Items.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id))
        {
            no++;
            var hasValues = i.MeasurementVersionId == null ? false : await db.MeasurementValues.AnyAsync(x => x.VersionId == i.MeasurementVersionId, ct);
            MeasurementVersionStatus? ms = i.MeasurementVersionId == null ? null : await db.MeasurementSetVersions.Where(v => v.Id == i.MeasurementVersionId).Select(v => (MeasurementVersionStatus?)v.Status).FirstOrDefaultAsync(ct);
            if (ms is not (MeasurementVersionStatus.Verified or MeasurementVersionStatus.Approved)) anyProvisional = true;
            var fabric = i.FabricVariantId == null ? null : await db.FabricVariants.Where(f => f.Id == i.FabricVariantId).Select(f => new { f.Name, Brand = f.Brand != null ? f.Brand.Name : null }).FirstOrDefaultAsync(ct);
            items.Add(new OrderItemDto(i.Id, i.GarmentId, i.Garment!.Name, i.Quantity, i.MeasurementSetId, i.MeasurementVersionId, ms, fabric?.Name, i.FabricMeters, i.FabricPrice, i.StitchingPrice, i.DesignPrice, i.LineTotal, i.Notes, fabric?.Brand, $"{o.OrderNumber}-{no}", hasValues));
        }
        string? addr = null;
        if (o.AddressId != null) addr = await db.CustomerAddresses.Where(a => a.Id == o.AddressId).Select(a => a.Line1 + ", " + a.City + " " + a.PostalCode).FirstOrDefaultAsync(ct);
        var depPct = await DepositPercentAsync(o, ct);
        return new OrderDetailDto(ToSummary(o), o.Subtotal, o.ServiceCharge, o.TaxAmount, o.DiscountAmount, o.VerificationExceptionApproved, o.CancellationReason, o.HoldReason, items,
            o.History.OrderBy(h => h.CreatedAtUtc).Select(h => new StatusHistoryDto(h.Status, h.CreatedAtUtc, h.Note)).ToList(), anyProvisional || o.QuotationStatus == QuotationStatus.Draft, addr, depPct, Math.Round(o.TotalAmount * depPct / 100m, 2), o.DiscountPercent);
    }

    /// <summary>The minimum deposit % for an order: the one its area's, fixed when it was priced, else the shop-wide setting.</summary>
    private async Task<decimal> DepositPercentAsync(StitchingOrder o, CancellationToken ct) => o.DepositPercent ?? await settings.GetAsync<decimal>("pricing.deposit_percent", ct);

    public async Task<OrderDetailDto> CancelAsync(Guid id, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new AppException("A reason is required.");
        var o = user.Role == UserRole.Customer ? await LoadOwnedAsync(id, ct) : await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        if (user.Role == UserRole.Customer && o.Status >= OrderStatus.Confirmed) throw new AppException("Confirmed orders must be cancelled through support.", 409);
        if (o.Status is OrderStatus.Cancelled or OrderStatus.Completed or OrderStatus.Delivered) throw new AppException("This order can no longer be cancelled.");
        await db.InTransactionAsync(async () =>
        {
            await ReleaseReservationsAsync(o, ct);
            o.CancellationReason = reason;
            var open = await db.VisitTasks.Where(v => v.OrderId == o.Id && v.Status != VisitStatus.Completed && v.Status != VisitStatus.Failed).ToListAsync(ct);
            open.ForEach(v => v.Status = VisitStatus.Failed);
            await SaveStatusAsync(o, OrderStatus.Cancelled, reason, ct);
            return 0;
        }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<List<PaymentDto>> PaymentsAsync(Guid orderId, CancellationToken ct)
    {
        await LoadForReadAsync(orderId, ct);
        return await db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).OrderBy(p => p.CreatedAtUtc).Select(p => new PaymentDto(p.Id, p.Amount, p.Method, p.Status, p.CreatedAtUtc)).ToListAsync(ct);
    }

    private async Task ValidatePayableAsync(StitchingOrder o, decimal amount, CancellationToken ct)
    {
        if (o.Status is OrderStatus.Cancelled) throw new AppException("This order was cancelled.", 409);
        if (o.QuotationStatus != QuotationStatus.Accepted && o.Status < OrderStatus.Confirmed) throw new AppException("The amount to pay is not ready yet. It is worked out as soon as the tailor has verified your measurements.", 409);
        var balance = o.TotalAmount - o.AmountPaid;
        if (amount <= 0 || amount > balance) throw new AppException($"Amount must be between 0.01 and the outstanding balance ({balance:0.00}).");
        if (decimal.Round(amount, 2) != amount) throw new AppException("Amount can have at most 2 decimal places.");
        var deposit = Math.Round(o.TotalAmount * await DepositPercentAsync(o, ct) / 100m, 2);
        if (o.Status < OrderStatus.Confirmed && o.AmountPaid + amount < deposit)
            throw new AppException($"A minimum deposit of {deposit:0.00} is required to confirm the order.");
    }

    /// <summary>Staff records an offline payment (cash / card machine / UPI at the counter). Idempotent.</summary>
    public async Task<OrderDetailDto> PayAsync(Guid orderId, PayRequest r, CancellationToken ct)
    {
        if (user.Role is null or UserRole.Customer or UserRole.AssistantTailor or UserRole.DeliveryAgent) throw AppException.Forbidden("Customers pay through online checkout.");
        if (r.Method == PaymentMethod.Online) throw new AppException("Online payments go through the payment gateway.");
        if (string.IsNullOrWhiteSpace(r.IdempotencyKey)) throw new AppException("Idempotency key is required.");
        var o = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == orderId, ct) ?? throw AppException.NotFound("Order");
        if (await db.Payments.AnyAsync(p => p.OrderId == orderId && p.IdempotencyKey == r.IdempotencyKey, ct)) return await DetailAsync(orderId, ct);
        await ValidatePayableAsync(o, r.Amount, ct);
        await db.InTransactionAsync(async () =>
        {
            db.Payments.Add(new PaymentTransaction { OrderId = o.Id, Amount = r.Amount, Method = r.Method, Status = PaymentStatus.Succeeded, IdempotencyKey = r.IdempotencyKey, IsDeposit = o.AmountPaid == 0, CompletedAtUtc = DateTime.UtcNow });
            o.AmountPaid += r.Amount;
            if (o.Status < OrderStatus.Confirmed) await ConfirmAsync(o, ct);
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        return await DetailAsync(orderId, ct);
    }

    // ---------------- Online payments (gateway) ----------------
    /// <summary>Customer starts an online payment: creates a Pending transaction and a gateway order. Idempotent per key.</summary>
    public async Task<CheckoutDto> InitiatePaymentAsync(Guid orderId, InitiatePaymentRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.IdempotencyKey) || r.IdempotencyKey.Length > 100) throw new AppException("Idempotency key is required.");
        var o = await LoadOwnedAsync(orderId, ct);
        if (await DepositPercentAsync(o, ct) <= 0)
            throw new AppException("This order is paid to the delivery person when it is delivered. No online payment is needed.", 409, "PAY_ON_DELIVERY");
        var existing = await db.Payments.FirstOrDefaultAsync(p => p.OrderId == orderId && p.IdempotencyKey == r.IdempotencyKey, ct);
        if (existing != null)
        {
            if (existing.Status != PaymentStatus.Pending || existing.GatewayOrderId == null) throw AppException.Conflict("This payment was already processed.");
            return ToCheckout(existing);
        }
        await ValidatePayableAsync(o, r.Amount, ct);
        var minor = (long)(r.Amount * 100m);
        var order = await gateway.CreateOrderAsync(minor, $"{o.OrderNumber}-{DateTime.UtcNow:HHmmss}", new Dictionary<string, string> { ["orderNumber"] = o.OrderNumber }, ct);
        var p = new PaymentTransaction
        {
            OrderId = o.Id, Amount = r.Amount, Method = PaymentMethod.Online, Status = PaymentStatus.Pending, IdempotencyKey = r.IdempotencyKey,
            IsDeposit = o.AmountPaid == 0, GatewayProvider = gateway.Provider, GatewayOrderId = order.Id
        };
        db.Payments.Add(p);
        await db.SaveChangesAsync(ct);
        return ToCheckout(p);
    }

    private CheckoutDto ToCheckout(PaymentTransaction p) => new(p.Id, gateway.Provider, gateway.PublicKeyId, p.GatewayOrderId!, (long)(p.Amount * 100m), "INR", gateway.IsMock);

    public async Task<PaymentStatusDto> PaymentStatusAsync(Guid paymentId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var p = await db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId && db.Orders.Any(o => o.Id == x.OrderId && o.Customer!.UserId == uid), ct) ?? throw AppException.NotFound("Payment");
        return new PaymentStatusDto(p.Id, p.Status, p.Amount, p.FailureReason);
    }

    /// <summary>Public checkout view data (used by the hosted checkout page; the payment id is an unguessable GUID).</summary>
    public async Task<(CheckoutDto Checkout, string Customer, string Email, string Phone, string OrderNumber)> CheckoutViewAsync(Guid paymentId, CancellationToken ct)
    {
        var p = await db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct) ?? throw AppException.NotFound("Payment");
        if (p.Status != PaymentStatus.Pending || p.GatewayOrderId == null) throw new AppException("This payment is no longer pending.", 410);
        var o = await db.Orders.AsNoTracking().Include(x => x.Customer).ThenInclude(c => c!.User).FirstAsync(x => x.Id == p.OrderId, ct);
        var u = o.Customer!.User!;
        return (ToCheckout(p), u.FullName, u.Email, u.Phone, o.OrderNumber);
    }

    /// <summary>Called after the checkout callback signature or a gateway webhook has been verified. Safe to call repeatedly.</summary>
    public async Task CompleteOnlinePaymentAsync(string gatewayOrderId, string gatewayPaymentId, CancellationToken ct)
    {
        var p = await db.Payments.FirstOrDefaultAsync(x => x.GatewayOrderId == gatewayOrderId, ct) ?? throw AppException.NotFound("Payment");
        if (p.Status == PaymentStatus.Succeeded || p.Status == PaymentStatus.Refunded) return;
        await db.InTransactionAsync(async () =>
        {
            var o = await db.Orders.Include(x => x.Items).FirstAsync(x => x.Id == p.OrderId, ct);
            p.Status = PaymentStatus.Succeeded; p.GatewayPaymentId = gatewayPaymentId; p.CompletedAtUtc = DateTime.UtcNow; p.FailureReason = null;
            o.AmountPaid += p.Amount;
            if (o.Status < OrderStatus.Confirmed && o.Status != OrderStatus.Cancelled) await ConfirmAsync(o, ct);
            db.AuditLogs.Add(new AuditLog { Action = "PaymentSucceeded", EntityName = nameof(PaymentTransaction), EntityId = p.Id.ToString(), NewValues = $"{p.Amount:0.00} via {p.GatewayProvider}", UserRole = "Gateway" });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        await notify.CustomerAsync(p.OrderId, "payment.received.customer");
    }

    public async Task FailOnlinePaymentAsync(string gatewayOrderId, string? reason, CancellationToken ct)
    {
        var p = await db.Payments.FirstOrDefaultAsync(x => x.GatewayOrderId == gatewayOrderId, ct);
        if (p is not { Status: PaymentStatus.Pending }) return;
        p.Status = PaymentStatus.Failed; p.FailureReason = reason?[..Math.Min(reason.Length, 400)] ?? "Payment failed";
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Admin refunds a succeeded online payment in full and reduces the amount paid.</summary>
    public async Task RefundAsync(Guid paymentId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new AppException("A reason is required.");
        var p = await db.Payments.FirstOrDefaultAsync(x => x.Id == paymentId, ct) ?? throw AppException.NotFound("Payment");
        if (p.Status != PaymentStatus.Succeeded) throw new AppException("Only successful payments can be refunded.", 409);
        var o = await db.Orders.FirstAsync(x => x.Id == p.OrderId, ct);
        if (o.Status >= OrderStatus.Cutting && o.Status != OrderStatus.Cancelled) throw new AppException("Production has started. Cancel the order or agree a partial adjustment first.", 409);
        if (p.Method == PaymentMethod.Online)
        {
            if (p.GatewayPaymentId == null) throw new AppException("Missing gateway payment reference.", 409);
            p.RefundReference = await gateway.RefundAsync(p.GatewayPaymentId, (long)(p.Amount * 100m), reason, ct);
        }
        p.Status = PaymentStatus.Refunded; o.AmountPaid = Math.Max(0, o.AmountPaid - p.Amount);
        await notify.CustomerAsync(o.Id, "payment.refund.customer");
        db.AuditLogs.Add(new AuditLog { UserId = user.UserId, UserRole = user.Role?.ToString(), Action = "PaymentRefunded", EntityName = nameof(PaymentTransaction), EntityId = p.Id.ToString(), NewValues = $"{p.Amount:0.00}", Reason = reason, CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Pricing ----------------
    /// <summary>
    /// Works out the price as soon as the order is placed and opens it for payment. The customer pays first; only then does the
    /// shop assign a field person, who just verifies the measurements. Safe to call repeatedly; it does nothing once the order
    /// is paid, confirmed or cancelled. Orders from the old flow (waiting at a verification or quotation step) are moved here too.
    /// </summary>
    public async Task PriceAsync(Guid id, string note, CancellationToken ct)
    {
        var o = await db.Orders.Include(x => x.Items).ThenInclude(i => i.Garment).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null || o.Status >= OrderStatus.Confirmed || o.AmountPaid > 0 || o.Items.Count == 0) return;

        decimal subtotal = 0;
        foreach (var i in o.Items)
        {
            var designIds = string.IsNullOrEmpty(i.DesignOptionIds) ? null : JsonSerializer.Deserialize<List<Guid>>(i.DesignOptionIds);
            i.FabricPrice = 0;
            if (o.FabricSource == FabricSource.CompanyProvided && i.FabricVariantId != null)
            {
                var f = await db.FabricVariants.AsNoTracking().FirstAsync(x => x.Id == i.FabricVariantId, ct);
                i.FabricPrice = Math.Round(i.FabricMeters * f.PricePerMeter, 2);
            }
            i.StitchingPrice = i.Garment!.BaseStitchingPrice * i.Quantity;
            i.DesignPrice = designIds == null ? 0 : await db.DesignOptions.Where(d => designIds.Contains(d.Id)).SumAsync(d => d.PriceSurcharge, ct) * i.Quantity;
            i.LineTotal = i.FabricPrice + i.StitchingPrice + i.DesignPrice;
            subtotal += i.LineTotal;
        }
        decimal service = 0, discountPct = 0;
        decimal? areaDeposit = null;
        if (o.AddressId != null)
        {
            var areaId = await db.CustomerAddresses.Where(a => a.Id == o.AddressId).Select(a => a.ServiceAreaId).FirstOrDefaultAsync(ct);
            var area = areaId == null ? null : await db.ServiceAreas.AsNoTracking().FirstOrDefaultAsync(s => s.Id == areaId, ct);
            if (area != null) { service = area.DeliveryFee + area.VisitFee; discountPct = area.DiscountPercent; areaDeposit = area.MinDepositPercent; }
        }
        var taxPct = await settings.GetAsync<decimal>("TaxPercent", ct);
        // The area's discount comes off the items; the visit/delivery fee is not discounted. Tax is charged on what is left.
        var discount = Math.Round(subtotal * discountPct / 100m, 2);
        o.Subtotal = subtotal; o.ServiceCharge = service; o.DiscountPercent = discountPct; o.DiscountAmount = discount;
        o.DepositPercent = areaDeposit; // null = follow the shop-wide setting
        o.TaxAmount = Math.Round((subtotal - discount + service) * taxPct / 100m, 2);
        o.TotalAmount = subtotal - discount + service + o.TaxAmount;
        o.QuotationStatus = QuotationStatus.Accepted; // internal meaning: "price is set, customer may pay"
        // With a minimum deposit of 0 there is nothing to pay first: the order is confirmed at once and the whole amount is
        // collected by the delivery person (or at the counter) when it is handed over.
        if (await DepositPercentAsync(o, ct) <= 0)
        {
            await db.InTransactionAsync(async () => { await ConfirmAsync(o, ct); await db.SaveChangesAsync(ct); return 0; }, ct);
            return;
        }
        var firstTime = o.Status != OrderStatus.AwaitingConfirmation;
        if (firstTime) await SaveStatusAsync(o, OrderStatus.AwaitingConfirmation, note, ct);
        else await db.SaveChangesAsync(ct);
        if (firstTime) await notify.CustomerAsync(o.Id, "quotation.ready.customer");
    }

    /// <summary>Orders still waiting for a deposit are confirmed when the minimum deposit is set to 0. Returns how many were confirmed.</summary>
    public async Task<int> ConfirmPendingOrdersAsync(CancellationToken ct)
    {
        var global = await settings.GetAsync<decimal>("pricing.deposit_percent", ct);
        var ids = await db.Orders.Where(x => x.Status == OrderStatus.AwaitingConfirmation && x.AmountPaid == 0 && (x.DepositPercent ?? global) <= 0).Select(x => x.Id).ToListAsync(ct);
        var confirmed = 0;
        foreach (var id in ids)
        {
            try
            {
                var o = await db.Orders.Include(x => x.Items).FirstAsync(x => x.Id == id, ct);
                await db.InTransactionAsync(async () => { await ConfirmAsync(o, ct); await db.SaveChangesAsync(ct); return 0; }, ct);
                confirmed++;
            }
            catch (AppException) { /* e.g. not enough stock: that order stays as it is */ }
        }
        return confirmed;
    }

    /// <summary>After the field person verifies (or an admin corrects) measurements, the production snapshot follows the new version.</summary>
    public async Task RefreshMeasurementSnapshotsAsync(Guid orderId, CancellationToken ct)
    {
        var o = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == orderId, ct);
        if (o is null || o.Status < OrderStatus.Confirmed || o.Status >= OrderStatus.Cutting) return;
        foreach (var i in o.Items.Where(i => i.ConfirmedSnapshot != null && i.MeasurementVersionId != null))
        {
            var ver = await db.MeasurementSetVersions.AsNoTracking().Include(v => v.Values).FirstAsync(v => v.Id == i.MeasurementVersionId, ct);
            var calcId = await db.CalculationHistory.Where(c => c.OrderItemId == i.Id).OrderByDescending(c => c.CreatedAtUtc).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
            i.ConfirmedSnapshot = JsonSerializer.Serialize(new
            {
                measurementVersionId = ver.Id, versionNumber = ver.VersionNumber, source = ver.Source.ToString(), status = ver.Status.ToString(),
                values = ver.Values.Select(v => new { v.MeasurementCode, v.Value, v.Unit }), i.DesignOptionIds, i.FabricMeters, i.FabricPrice, i.StitchingPrice, i.DesignPrice, i.LineTotal, calculationId = calcId
            });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ApproveExceptionAsync(Guid id, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new AppException("A reason is required for a verification exception.");
        var o = await db.Orders.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        o.VerificationExceptionApproved = true; o.ExceptionReason = reason;
        db.AuditLogs.Add(new AuditLog { UserId = user.UserId, UserRole = user.Role?.ToString(), Action = "VerificationExceptionApproved", EntityName = nameof(StitchingOrder), EntityId = id.ToString(), Reason = reason, CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Staff: lifecycle ----------------
    private static readonly Dictionary<OrderStatus, OrderStatus[]> Manual = new()
    {
        [OrderStatus.Confirmed] = [OrderStatus.FabricPending, OrderStatus.FabricReceived, OrderStatus.OnHold],
        [OrderStatus.FabricPending] = [OrderStatus.FabricReceived, OrderStatus.OnHold],
        [OrderStatus.FabricReceived] = [OrderStatus.OnHold],
        [OrderStatus.ReadyForCollection] = [OrderStatus.Completed, OrderStatus.OnHold],
        [OrderStatus.OutForDelivery] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [OrderStatus.Completed],
    };

    public async Task<OrderDetailDto> SetStatusAsync(Guid id, SetStatusRequest r, CancellationToken ct)
    {
        var o = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        if (r.Status == OrderStatus.OnHold && string.IsNullOrWhiteSpace(r.Note)) throw new AppException("A reason is required to put an order on hold.");
        if (o.Status == OrderStatus.OnHold)
        {
            if (r.Status == OrderStatus.OnHold) return await DetailAsync(id, ct);
            o.HoldReason = null; await SaveStatusAsync(o, r.Status, r.Note ?? "Resumed", ct); return await DetailAsync(id, ct);
        }
        var ok = Manual.TryGetValue(o.Status, out var allowed) && allowed.Contains(r.Status)
                 || o.Status == OrderStatus.ReadyForCollection && r.Status == OrderStatus.OutForDelivery && o.FulfilmentType == FulfilmentType.HomeService;
        if (!ok) throw new AppException($"Cannot move order from {o.Status} to {r.Status}.", 409);
        if (r.Status == OrderStatus.Completed && o.AmountPaid < o.TotalAmount) throw new AppException("Collect the outstanding balance before completing the order.", 409);
        if (r.Status == OrderStatus.OnHold) o.HoldReason = r.Note;
        await SaveStatusAsync(o, r.Status, r.Note, ct);
        return await DetailAsync(id, ct);
    }

    // ---------------- Production ----------------
    public async Task<Guid> AssignProductionAsync(AssignProductionRequest r, CancellationToken ct)
    {
        var item = await db.OrderItems.Include(i => i.Order).FirstOrDefaultAsync(i => i.Id == r.OrderItemId, ct) ?? throw AppException.NotFound("Order item");
        var o = item.Order!;
        if (o.Status is not (OrderStatus.Confirmed or OrderStatus.FabricReceived or OrderStatus.FabricPending or OrderStatus.Rework or OrderStatus.Cutting or OrderStatus.Stitching))
            throw new AppException($"Order in status {o.Status} cannot be sent to production.", 409);
        await EnsureProductionGateAsync(o, item, ct);
        if (o.FabricSource == FabricSource.CustomerProvided)
        {
            var accepted = await db.FabricHandovers.AnyAsync(h => h.OrderId == o.Id && h.Items.All(x => x.AcceptedQuantity != null && x.AcceptedQuantity > 0), ct);
            if (!accepted) throw new AppException("Inspect and accept the customer's fabric before production.", 409);
        }
        if (!await db.Users.AnyAsync(u => u.Id == r.ProductionTailorId && u.Role == UserRole.ProductionTailor && u.IsActive, ct)) throw AppException.NotFound("Production tailor");
        if (await db.ProductionTasks.AnyAsync(t => t.OrderItemId == item.Id && t.Stage != ProductionStage.Completed, ct)) throw AppException.Conflict("This item is already in production.");
        var t = new ProductionTask { OrderItemId = item.Id, ProductionTailorId = r.ProductionTailorId, DueDateUtc = r.DueDateUtc, Instructions = r.Instructions };
        db.ProductionTasks.Add(t);
        await db.SaveChangesAsync(ct);
        return t.Id;
    }

    public async Task<List<ProductionTaskDto>> TasksAsync(bool mineOnly, CancellationToken ct)
    {
        var q = db.ProductionTasks.AsNoTracking().Where(t => t.Stage != ProductionStage.Completed);
        if (mineOnly) { var uid = user.RequireUserId(); q = q.Where(t => t.ProductionTailorId == uid); }
        var rows = await q.Select(t => new { t.Id, t.OrderItemId, Order = t.OrderItem!.Order!.OrderNumber, Garment = t.OrderItem.Garment!.Name, t.Stage, t.ProductionTailorId, t.DueDateUtc, t.Instructions, t.OrderItem.MeasurementVersionId, t.OrderItem.OrderId, Est = t.OrderItem.FabricMeters, Started = t.StartedAtUtc != null, t.ActualFabricMeters }).ToListAsync(ct);
        var ids = rows.Select(x => x.ProductionTailorId).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(x => new ProductionTaskDto(x.Id, x.OrderItemId, x.OrderId, x.Order, x.Garment, x.Stage, names.GetValueOrDefault(x.ProductionTailorId, ""), x.DueDateUtc, x.Instructions, x.MeasurementVersionId, x.Est, x.Started, x.ActualFabricMeters)).ToList();
    }

    /// <summary>Completed production tasks that have not yet passed a quality check.</summary>
    public async Task<List<ProductionTaskDto>> QcQueueAsync(CancellationToken ct)
    {
        var rows = await db.ProductionTasks.AsNoTracking()
            .Where(t => t.Stage == ProductionStage.Completed && !db.QualityChecks.Any(q => q.ProductionTaskId == t.Id && q.Passed))
            .Select(t => new { t.Id, t.OrderItemId, Order = t.OrderItem!.Order!.OrderNumber, Garment = t.OrderItem.Garment!.Name, t.Stage, t.ProductionTailorId, t.DueDateUtc, t.Instructions, t.OrderItem.MeasurementVersionId, t.OrderItem.OrderId, Est = t.OrderItem.FabricMeters, Started = t.StartedAtUtc != null, t.ActualFabricMeters }).ToListAsync(ct);
        var ids = rows.Select(x => x.ProductionTailorId).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(x => new ProductionTaskDto(x.Id, x.OrderItemId, x.OrderId, x.Order, x.Garment, x.Stage, names.GetValueOrDefault(x.ProductionTailorId, ""), x.DueDateUtc, x.Instructions, x.MeasurementVersionId, x.Est, x.Started, x.ActualFabricMeters)).ToList();
    }

    public async Task AdvanceTaskAsync(Guid taskId, decimal? actualFabricMeters, CancellationToken ct)
    {
        var t = await db.ProductionTasks.Include(x => x.OrderItem).ThenInclude(i => i!.Order).FirstOrDefaultAsync(x => x.Id == taskId, ct) ?? throw AppException.NotFound("Task");
        if (user.Role == UserRole.ProductionTailor && t.ProductionTailorId != user.UserId) throw AppException.Forbidden();
        var o = t.OrderItem!.Order!;
        await EnsureProductionGateAsync(o, t.OrderItem, ct);
        await db.InTransactionAsync(async () =>
        {
            if (t.Stage == ProductionStage.Cutting)
            {
                if (t.StartedAtUtc == null)
                {
                    t.StartedAtUtc = DateTime.UtcNow;
                    await IssueFabricAsync(t.OrderItem, ct);
                    if (o.Status < OrderStatus.Cutting) await SaveStatusAsync(o, OrderStatus.Cutting, "Cutting started", ct);
                    await db.SaveChangesAsync(ct);
                    return 0;
                }
                if (actualFabricMeters != null)
                {
                    if (actualFabricMeters <= 0 || actualFabricMeters > 200) throw new AppException("Enter the fabric used in metres (more than 0).");
                    t.ActualFabricMeters = decimal.Round(actualFabricMeters.Value, 2); t.ActualRecordedAtUtc = DateTime.UtcNow;
                }
                t.Stage = ProductionStage.Stitching;
                await SaveStatusAsync(o, OrderStatus.Stitching, "Stitching started", ct);
            }
            else if (t.Stage == ProductionStage.Stitching) { t.Stage = ProductionStage.Finishing; await SaveStatusAsync(o, OrderStatus.Finishing, "Finishing", ct); }
            else if (t.Stage == ProductionStage.Finishing) { t.CompletedAtUtc = DateTime.UtcNow; t.Stage = ProductionStage.Completed; await SaveStatusAsync(o, OrderStatus.QualityCheck, "Sent for quality check", ct); }
            else throw new AppException("Task is already completed.");
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    public async Task RecordQualityAsync(Guid taskId, QualityRequest r, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var t = await db.ProductionTasks.Include(x => x.OrderItem).ThenInclude(i => i!.Order).ThenInclude(o => o!.Items).FirstOrDefaultAsync(x => x.Id == taskId, ct) ?? throw AppException.NotFound("Task");
        if (t.Stage != ProductionStage.Completed) throw new AppException("Production must be completed before quality check.");
        if (!r.Passed && string.IsNullOrWhiteSpace(r.DefectNotes)) throw new AppException("Describe the defect for a failed check.");
        var o = t.OrderItem!.Order!;
        await attachments.LinkAsync(r.PhotoIds ?? [], AttachmentKind.QualityDefect, o.Id, ct);
        db.QualityChecks.Add(new QualityCheck { ProductionTaskId = t.Id, CheckedByUserId = uid, Passed = r.Passed, ChecklistJson = r.ChecklistJson, DefectNotes = r.DefectNotes, ReworkRequired = !r.Passed, PhotoIdsJson = r.PhotoIds is { Count: > 0 } ? System.Text.Json.JsonSerializer.Serialize(r.PhotoIds) : null });
        if (!r.Passed)
        {
            t.Stage = ProductionStage.Finishing; t.CompletedAtUtc = null; t.Instructions = "REWORK: " + r.DefectNotes;
            await SaveStatusAsync(o, OrderStatus.Rework, "Quality failed: " + r.DefectNotes, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
            var itemIds = o.Items.Select(i => i.Id).ToList();
            var allPassed = true;
            foreach (var iid in itemIds)
            {
                var last = await db.ProductionTasks.Where(p => p.OrderItemId == iid).OrderByDescending(p => p.CreatedAtUtc).FirstOrDefaultAsync(ct);
                if (last == null || last.Stage != ProductionStage.Completed || !await db.QualityChecks.AnyAsync(q => q.ProductionTaskId == last.Id && q.Passed, ct)) { allPassed = false; break; }
            }
            if (allPassed) await SaveStatusAsync(o, OrderStatus.ReadyForCollection, "All garments passed quality", ct);
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Dashboard ----------------
    // ---------------- internals ----------------
    private async Task ConfirmAsync(StitchingOrder o, CancellationToken ct)
    {
        // Immutable snapshots + stock reservation (company fabric), all inside the caller's transaction.
        foreach (var i in o.Items)
        {
            var ver = await db.MeasurementSetVersions.AsNoTracking().Include(v => v.Values).FirstAsync(v => v.Id == i.MeasurementVersionId, ct);
            var calcId = await db.CalculationHistory.Where(c => c.OrderItemId == i.Id).OrderByDescending(c => c.CreatedAtUtc).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
            i.ConfirmedSnapshot = JsonSerializer.Serialize(new
            {
                measurementVersionId = ver.Id, versionNumber = ver.VersionNumber, source = ver.Source.ToString(), status = ver.Status.ToString(),
                values = ver.Values.Select(v => new { v.MeasurementCode, v.Value, v.Unit }), i.DesignOptionIds, i.FabricMeters, i.FabricPrice, i.StitchingPrice, i.DesignPrice, i.LineTotal, calculationId = calcId
            });
            if (o.FabricSource == FabricSource.CompanyProvided && i.FabricVariantId != null)
            {
                var f = await db.FabricVariants.FirstAsync(x => x.Id == i.FabricVariantId, ct);
                if (f.StockMeters - f.ReservedMeters < i.FabricMeters) throw AppException.Conflict($"Insufficient stock for '{f.Name}'.");
                f.ReservedMeters += i.FabricMeters;
                db.StockTransactions.Add(new StockTransaction { FabricVariantId = f.Id, Type = StockTransactionType.Reserve, QuantityMeters = i.FabricMeters, OrderId = o.Id, PerformedByUserId = user.UserId ?? Guid.Empty, Note = o.OrderNumber });
            }
        }
        o.ConfirmedAtUtc = DateTime.UtcNow;
        var garmentIds = o.Items.Select(x => x.GarmentId).ToList();
        var lead = await db.Garments.Where(g => garmentIds.Contains(g.Id)).MaxAsync(g => (int?)g.EstimatedDays, ct) ?? 7;
        o.PromisedAtUtc = o.ConfirmedAtUtc.Value.AddDays(lead);
        await SaveStatusAsync(o, OrderStatus.Confirmed, o.AmountPaid > 0 ? "Order confirmed (deposit received)" : "Order confirmed (no deposit required; paid on delivery)", ct, save: false);
    }

    private async Task IssueFabricAsync(StitchingOrderItem item, CancellationToken ct)
    {
        if (item.FabricVariantId == null) return;
        var already = await db.StockTransactions.AnyAsync(s => s.OrderId == item.OrderId && s.Type == StockTransactionType.Issue && s.Note == item.Id.ToString(), ct);
        if (already) return;
        var f = await db.FabricVariants.FirstAsync(x => x.Id == item.FabricVariantId, ct);
        f.ReservedMeters = Math.Max(0, f.ReservedMeters - item.FabricMeters); f.StockMeters -= item.FabricMeters;
        db.StockTransactions.Add(new StockTransaction { FabricVariantId = f.Id, Type = StockTransactionType.Issue, QuantityMeters = item.FabricMeters, OrderId = item.OrderId, PerformedByUserId = user.UserId ?? Guid.Empty, Note = item.Id.ToString() });
    }

    private async Task ReleaseReservationsAsync(StitchingOrder o, CancellationToken ct)
    {
        if (o.FabricSource != FabricSource.CompanyProvided) return;
        foreach (var i in o.Items.Where(x => x.FabricVariantId != null))
        {
            var reserved = await db.StockTransactions.AnyAsync(s => s.OrderId == o.Id && s.Type == StockTransactionType.Reserve && s.FabricVariantId == i.FabricVariantId, ct);
            var issued = await db.StockTransactions.AnyAsync(s => s.OrderId == o.Id && s.Type == StockTransactionType.Issue && s.Note == i.Id.ToString(), ct);
            if (!reserved || issued) continue;
            var f = await db.FabricVariants.FirstAsync(x => x.Id == i.FabricVariantId, ct);
            f.ReservedMeters = Math.Max(0, f.ReservedMeters - i.FabricMeters);
            db.StockTransactions.Add(new StockTransaction { FabricVariantId = f.Id, Type = StockTransactionType.ReleaseReservation, QuantityMeters = i.FabricMeters, OrderId = o.Id, PerformedByUserId = user.UserId ?? Guid.Empty });
        }
    }

    /// <summary>Production gate (6.4): only verified/approved versions, unless an audited exception exists.</summary>
    private async Task EnsureProductionGateAsync(StitchingOrder o, StitchingOrderItem item, CancellationToken ct)
    {
        if (o.VerificationExceptionApproved) return;
        var st = await db.MeasurementSetVersions.Where(v => v.Id == item.MeasurementVersionId).Select(v => (MeasurementVersionStatus?)v.Status).FirstOrDefaultAsync(ct);
        if (st is not (MeasurementVersionStatus.Verified or MeasurementVersionStatus.Approved))
            throw new AppException("Production blocked: measurements are not verified/approved.", 409);
        if (item.ConfirmedSnapshot != null && item.MeasurementVersionId != null)
        {
            using var doc = JsonDocument.Parse(item.ConfirmedSnapshot);
            if (doc.RootElement.TryGetProperty("measurementVersionId", out var mv) && mv.GetGuid() != item.MeasurementVersionId)
                throw new AppException("Measurements changed after confirmation; re-approval is required.", 409);
        }
    }

    /// <summary>Status changes driven by doorstep delivery. Saves everything pending on this context.</summary>
    public async Task ApplyDeliveryStatusAsync(StitchingOrder o, OrderStatus status, string note, CancellationToken ct, bool notifyCustomer = true)
    {
        await SaveStatusAsync(o, status, note, ct, save: false);
        await db.SaveChangesAsync(ct);
        if (notifyCustomer) await NotifyMilestoneAsync(o, status);
    }

    private async Task SaveStatusAsync(StitchingOrder o, OrderStatus s, string? note, CancellationToken ct, bool save = true)
    {
        o.Status = s;
        db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = o.Id, Status = s, ChangedByUserId = user.UserId, Note = note });
        db.AuditLogs.Add(new AuditLog { UserId = user.UserId, UserRole = user.Role?.ToString(), Action = "OrderStatusChanged", EntityName = nameof(StitchingOrder), EntityId = o.Id.ToString(), NewValues = s.ToString(), Reason = note, CorrelationId = user.CorrelationId });
        if (save)
        {
            await db.SaveChangesAsync(ct);
            await NotifyMilestoneAsync(o, s);
        }
    }

    /// <summary>Customer-facing milestones only. The wording lives in the notification templates (admin-editable).</summary>
    private Task NotifyMilestoneAsync(StitchingOrder o, OrderStatus s)
    {
        var key = s switch
        {
            OrderStatus.Cutting => "order.production.customer",
            OrderStatus.ReadyForCollection => o.FulfilmentType == FulfilmentType.ShopService ? "order.ready.shop" : "order.ready.home",
            OrderStatus.OutForDelivery => "order.outfordelivery.customer",
            OrderStatus.Delivered => "order.delivered.customer",
            OrderStatus.OnHold => "order.onhold.customer",
            OrderStatus.Cancelled when user.Role != UserRole.Customer => "order.cancelled.customer",
            _ => null
        };
        return key is null ? Task.CompletedTask : notify.CustomerAsync(o.Id, key);
    }

    private async Task<StitchingOrder> LoadOwnedAsync(Guid id, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var o = await db.Orders.Include(x => x.Items).Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        if (o.Customer!.UserId != uid) throw AppException.NotFound("Order");
        return o;
    }

    private async Task<StitchingOrder> LoadForReadAsync(Guid id, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var o = await db.Orders.AsNoTracking().Include(x => x.Customer).ThenInclude(c => c!.User).Include(x => x.Items).ThenInclude(i => i.Garment).Include(x => x.History)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Order");
        switch (user.Role)
        {
            case UserRole.Customer when o.Customer!.UserId != uid: throw AppException.NotFound("Order");
            case UserRole.DeliveryAgent: throw AppException.Forbidden();   // delivery staff use their own, narrower endpoints
            case UserRole.AssistantTailor when !await db.VisitTasks.AnyAsync(v => v.OrderId == id && v.AssistantTailorId == uid, ct): throw AppException.Forbidden();
            case UserRole.ProductionTailor when !await db.ProductionTasks.AnyAsync(t => t.OrderItem!.OrderId == id && t.ProductionTailorId == uid, ct): throw AppException.Forbidden();
        }
        return o;
    }

    private static IQueryable<OrderSummaryDto> SummaryQuery(IQueryable<StitchingOrder> q) => q.Select(o => new OrderSummaryDto(o.Id, o.OrderNumber, o.Customer!.User!.FullName, o.Status,
        o.FabricSource, o.FulfilmentType, o.TotalAmount, o.AmountPaid, o.QuotationStatus, o.CreatedAtUtc, o.Items.Count));

    private static OrderSummaryDto ToSummary(StitchingOrder o) => new(o.Id, o.OrderNumber, o.Customer!.User!.FullName, o.Status, o.FabricSource, o.FulfilmentType,
        o.TotalAmount, o.AmountPaid, o.QuotationStatus, o.CreatedAtUtc, o.Items.Count);

    private async Task<string> NextOrderNumberAsync(CancellationToken ct)
    {
        var n = await db.Orders.IgnoreQueryFilters().CountAsync(ct) + 1;
        return $"SM-{DateTime.UtcNow:yyMMdd}-{n:D5}";
    }
}

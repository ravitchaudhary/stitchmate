using StitchMate.Domain.Common;

namespace StitchMate.Domain.Entities;

public class FabricType : BaseEntity
{
    public string Name { get; set; } = "";
    public decimal ShrinkagePercent { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A purchasable company fabric variant (type + colour/pattern + width).</summary>
public class FabricVariant : BaseEntity
{
    public Guid FabricTypeId { get; set; }
    public FabricType? FabricType { get; set; }
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public string? Pattern { get; set; }
    public decimal WidthInches { get; set; } = 44;
    public decimal PricePerMeter { get; set; }
    public decimal StockMeters { get; set; }
    public decimal ReservedMeters { get; set; }
    public decimal ReorderLevel { get; set; }
    public Guid? ImageId { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? BrandId { get; set; }
    public FabricBrand? Brand { get; set; }
    /// <summary>What this cloth is suited to (shirt, pant, kurta…). A fabric can suit several.</summary>
    public List<FabricCategoryLink> Categories { get; set; } = new();
    public decimal AvailableMeters => StockMeters - ReservedMeters;
}

public class StockTransaction : BaseEntity
{
    public Guid FabricVariantId { get; set; }
    public StockTransactionType Type { get; set; }
    public decimal QuantityMeters { get; set; }
    public Guid? OrderId { get; set; }
    public Guid PerformedByUserId { get; set; }
    public string? Note { get; set; }
}

public class ConsumptionRule : BaseEntity
{
    public string Name { get; set; } = "";
    public Guid GarmentId { get; set; }
    public decimal? FabricWidthInches { get; set; }
    public Guid? FabricTypeId { get; set; }
    public decimal BaseMeters { get; set; }
    /// <summary>Optional measurement band e.g. chest 38-42 adds extra.</summary>
    public string? BandMeasurementCode { get; set; }
    public decimal? BandMin { get; set; }
    public decimal? BandMax { get; set; }
    public decimal BandAdjustmentMeters { get; set; }
    public decimal CuttingAllowanceMeters { get; set; }
    public decimal WastagePercent { get; set; } = 5;
    public decimal RoundingIncrement { get; set; } = 0.25m;
    public int Priority { get; set; } = 100;
    public int Version { get; set; } = 1;
    public DateTime EffectiveFromUtc { get; set; } = DateTime.UtcNow.Date;
    public DateTime? EffectiveToUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CalculationHistory : BaseEntity
{
    public Guid? OrderItemId { get; set; }
    public Guid GarmentId { get; set; }
    public Guid? MeasurementVersionId { get; set; }
    public bool IsProvisional { get; set; }
    public Guid? RuleId { get; set; }
    public int? RuleVersion { get; set; }
    public decimal UnroundedMeters { get; set; }
    public decimal RoundedMeters { get; set; }
    public string InputSnapshot { get; set; } = "{}";
    public string Explanation { get; set; } = "";
}

public class StitchingOrder : BaseEntity
{
    public string OrderNumber { get; set; } = "";
    public Guid CustomerProfileId { get; set; }
    public CustomerProfile? Customer { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Draft;
    public FabricSource FabricSource { get; set; }
    public FulfilmentType FulfilmentType { get; set; }
    public Guid? AddressId { get; set; }
    public DateTime? PreferredSlotStartUtc { get; set; }
    public decimal Subtotal { get; set; }
    public decimal ServiceCharge { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    /// <summary>The area's discount % when the order was priced.</summary>
    public decimal DiscountPercent { get; set; }
    /// <summary>The area's minimum deposit % fixed when the order was priced; null means follow the shop-wide setting.</summary>
    public decimal? DepositPercent { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal AmountPaid { get; set; }
    public QuotationStatus QuotationStatus { get; set; } = QuotationStatus.Draft;
    public DateTime? ConfirmedAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public string? HoldReason { get; set; }
    public bool VerificationExceptionApproved { get; set; }
    public string? ExceptionReason { get; set; }
    /// <summary>The date promised to the customer: confirmation plus the longest lead time of the garments. Staff can move it (with a reason).</summary>
    public DateTime? PromisedAtUtc { get; set; }
    /// <summary>Rush orders are flagged and sort first on the order board.</summary>
    public bool IsRush { get; set; }
    public List<StitchingOrderItem> Items { get; set; } = new();
    public List<OrderStatusHistory> History { get; set; } = new();
}

public class StitchingOrderItem : BaseEntity
{
    public Guid OrderId { get; set; }
    public StitchingOrder? Order { get; set; }
    public Guid GarmentId { get; set; }
    public Garment? Garment { get; set; }
    public Guid MeasurementSetId { get; set; }
    public Guid? MeasurementVersionId { get; set; }
    public Guid? FabricVariantId { get; set; }
    public string? DesignOptionIds { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal FabricMeters { get; set; }
    public decimal FabricPrice { get; set; }
    public decimal StitchingPrice { get; set; }
    public decimal DesignPrice { get; set; }
    public decimal LineTotal { get; set; }
    public string? Notes { get; set; }
    /// <summary>JSON snapshots taken at confirmation (measurements, design, calculation, price).</summary>
    public string? ConfirmedSnapshot { get; set; }
}

public class OrderStatusHistory : BaseEntity
{
    public Guid OrderId { get; set; }
    public OrderStatus Status { get; set; }
    public Guid? ChangedByUserId { get; set; }
    public string? Note { get; set; }
}

public class ProductionTask : BaseEntity
{
    public Guid OrderItemId { get; set; }
    public StitchingOrderItem? OrderItem { get; set; }
    public Guid ProductionTailorId { get; set; }
    public ProductionStage Stage { get; set; } = ProductionStage.Cutting;
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime? DueDateUtc { get; set; }
    public string? Instructions { get; set; }
    /// <summary>Metres of fabric actually used, recorded when cutting finishes. Compared with the estimate in the consumption-variance report.</summary>
    public decimal? ActualFabricMeters { get; set; }
    public DateTime? ActualRecordedAtUtc { get; set; }
}

public class QualityCheck : BaseEntity
{
    public Guid ProductionTaskId { get; set; }
    public Guid CheckedByUserId { get; set; }
    public bool Passed { get; set; }
    public string? ChecklistJson { get; set; }
    public string? DefectNotes { get; set; }
    public bool ReworkRequired { get; set; }
    public string? PhotoIdsJson { get; set; }
}

public class PaymentTransaction : BaseEntity
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public string? GatewayReference { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public bool IsDeposit { get; set; }
    public string? GatewayProvider { get; set; }
    public string? GatewayOrderId { get; set; }
    public string? GatewayPaymentId { get; set; }
    public string? FailureReason { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? RefundReference { get; set; }
}

/// <summary>A private uploaded photo. The bytes live in object storage; this row holds metadata and drives authorization.</summary>
public class Attachment : BaseEntity
{
    public AttachmentKind Kind { get; set; }
    public Guid? OrderId { get; set; }
    public Guid UploadedByUserId { get; set; }
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    /// <summary>False until referenced by a handover item / correction / quality check; unlinked uploads are purged after 24h.</summary>
    public bool IsLinked { get; set; }
}

/// <summary>A private staff note on an order (instructions, calls with the customer, issues). Never shown to the customer.</summary>
public class OrderNote : BaseEntity
{
    public Guid OrderId { get; set; }
    public string Text { get; set; } = "";
    public Guid AuthorUserId { get; set; }
}

public class FabricBrand : BaseEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Guid? LogoImageId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>A wear category for cloth: Shirt, Pant, Kurta, Suit…</summary>
public class FabricCategory : BaseEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public class FabricCategoryLink
{
    public Guid FabricVariantId { get; set; }
    public Guid FabricCategoryId { get; set; }
}

/// <summary>One attempt to take a finished order to the customer's door.</summary>
public class DeliveryTask : BaseEntity
{
    public Guid OrderId { get; set; }
    public StitchingOrder? Order { get; set; }
    public Guid AgentId { get; set; }
    public AppUser? Agent { get; set; }
    public Guid AddressId { get; set; }
    public CustomerAddress? Address { get; set; }
    public DateTime ScheduledUtc { get; set; }
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Assigned;
    public Guid AssignedByUserId { get; set; }
    public string? Note { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int CodeAttempts { get; set; }
    public string? ReceivedBy { get; set; }
    public decimal CashCollected { get; set; }
    public PaymentMethod? CollectedMethod { get; set; }
    public Guid? ProofPhotoId { get; set; }
    public string? FailureReason { get; set; }
}

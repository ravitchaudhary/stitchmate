using StitchMate.Domain.Common;

namespace StitchMate.Domain.Entities;

public class MeasurementSet : BaseEntity
{
    public Guid MeasurementProfileId { get; set; }
    public MeasurementProfile? MeasurementProfile { get; set; }
    public Guid GarmentId { get; set; }
    public Garment? Garment { get; set; }
    public List<MeasurementSetVersion> Versions { get; set; } = new();
}

/// <summary>Immutable once submitted. Corrections create a new version linked via PreviousVersionId.</summary>
public class MeasurementSetVersion : BaseEntity
{
    public Guid MeasurementSetId { get; set; }
    public MeasurementSet? MeasurementSet { get; set; }
    public int VersionNumber { get; set; }
    public Guid? PreviousVersionId { get; set; }
    public MeasurementSource Source { get; set; }
    public MeasurementVersionStatus Status { get; set; }
    public Guid CreatedByUserId { get; set; }
    public bool IsLocked { get; set; }
    public DateTime? CustomerAcknowledgedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? Notes { get; set; }
    public List<MeasurementValue> Values { get; set; } = new();
}

public class MeasurementValue : BaseEntity
{
    public Guid VersionId { get; set; }
    public string MeasurementCode { get; set; } = "";
    public decimal Value { get; set; }
    public string Unit { get; set; } = "in";
    public decimal NormalizedValueCm { get; set; }
    public FieldVerificationStatus VerificationStatus { get; set; }
}

public class MeasurementChangeHistory : BaseEntity
{
    public Guid VersionId { get; set; }
    public Guid PreviousVersionId { get; set; }
    public string MeasurementCode { get; set; } = "";
    public decimal? PreviousValue { get; set; }
    public string? PreviousUnit { get; set; }
    public decimal? NewValue { get; set; }
    public string? NewUnit { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string ChangedByRole { get; set; } = "";
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
    public string Reason { get; set; } = "";
    public FieldVerificationStatus VerificationStatus { get; set; }
    public Guid? PhotoId { get; set; }
}

public class VisitTask : BaseEntity
{
    public Guid OrderId { get; set; }
    public StitchingOrder? Order { get; set; }
    public Guid AssistantTailorId { get; set; }
    public AppUser? AssistantTailor { get; set; }
    public Guid? AddressId { get; set; }
    public CustomerAddress? Address { get; set; }
    public DateTime ScheduledStartUtc { get; set; }
    public DateTime ScheduledEndUtc { get; set; }
    public VisitStatus Status { get; set; } = VisitStatus.Assigned;
    public Guid AssignedByUserId { get; set; }
    public string? FailureReason { get; set; }
    public string? VisitReport { get; set; }
    public DateTime? ArrivedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public List<VisitStatusHistory> History { get; set; } = new();
}

public class VisitStatusHistory : BaseEntity
{
    public Guid VisitTaskId { get; set; }
    public VisitStatus Status { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string? Note { get; set; }
}

public class FabricHandover : BaseEntity
{
    public Guid VisitTaskId { get; set; }
    public Guid OrderId { get; set; }
    public string ReceiptNumber { get; set; } = "";
    public Guid RecordedByUserId { get; set; }
    public HandoverAckMethod? AckMethod { get; set; }
    public DateTime? CustomerAcknowledgedAtUtc { get; set; }
    public string? OtpHash { get; set; }
    public DateTime? OtpExpiresUtc { get; set; }
    public string? InspectionNote { get; set; }
    public List<HandoverItem> Items { get; set; } = new();
}

public class HandoverItem : BaseEntity
{
    public Guid FabricHandoverId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "m";
    public string Condition { get; set; } = "Good";
    public Guid? PhotoId { get; set; }
    public decimal? AcceptedQuantity { get; set; }
    public string? InspectionRemark { get; set; }
}

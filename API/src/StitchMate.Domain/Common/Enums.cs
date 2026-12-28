namespace StitchMate.Domain.Common;

public enum UserRole { Customer = 1, AssistantTailor = 2, Admin = 3, OrderManager = 4, InventoryStaff = 5, ProductionTailor = 6, QualityChecker = 7, Supervisor = 8, DeliveryAgent = 9 }

public enum DeliveryStatus { Assigned = 1, OutForDelivery = 2, Delivered = 3, Failed = 4, Cancelled = 5 }

public enum Gender { Male = 1, Female = 2, Unisex = 3 }

public enum MeasurementSource { CustomerEntered = 1, AssistantTailorVerified = 2, AdminCorrected = 3 }

public enum MeasurementVersionStatus { Draft = 1, CustomerSubmitted = 2, VerificationPending = 3, Verified = 4, NeedsReview = 5, Approved = 6, Superseded = 7 }

public enum FieldVerificationStatus { Unverified = 0, Verified = 1, Corrected = 2, NotMeasurable = 3, NeedsFollowUp = 4 }

public enum VisitStatus { Assigned = 1, Accepted = 2, EnRoute = 3, Arrived = 4, InProgress = 5, Completed = 6, Rescheduled = 7, Failed = 8 }

public enum FabricSource { CustomerProvided = 1, CompanyProvided = 2 }

public enum FulfilmentType { ShopService = 1, HomeService = 2 }

public enum OrderStatus
{
    Draft = 1, VerificationPending = 2, VisitAssigned = 3, ReviewRequired = 4, Verified = 5,
    Quoted = 6, AwaitingConfirmation = 7, Confirmed = 8, FabricPending = 9, FabricReceived = 10,
    Cutting = 11, Stitching = 12, Finishing = 13, QualityCheck = 14, Rework = 15,
    ReadyForCollection = 16, OutForDelivery = 17, Delivered = 18, Completed = 19, Cancelled = 20, OnHold = 21
}

public enum ProductionStage { Cutting = 1, Stitching = 2, Finishing = 3, Completed = 4 }

public enum StockTransactionType { Receipt = 1, Reserve = 2, Issue = 3, Return = 4, Adjustment = 5, ReleaseReservation = 6 }

public enum PaymentMethod { Online = 1, Cash = 2, Card = 3, Upi = 4 }

public enum PaymentStatus { Pending = 1, Succeeded = 2, Failed = 3, Refunded = 4 }

public enum HandoverAckMethod { Otp = 1, Signature = 2, InApp = 3 }

public enum QuotationStatus { Draft = 1, Sent = 2, Accepted = 3, Rejected = 4, Expired = 5 }

public enum NotificationType { General = 0, VisitAssigned = 1, VisitUpdate = 2, MeasurementVerified = 3, ReviewRequired = 4, QuotationReady = 5, PaymentUpdate = 6, OrderUpdate = 7, FabricReceipt = 8 }

public enum AttachmentKind { HandoverItem = 1, MeasurementEvidence = 2, QualityDefect = 3, CatalogImage = 4, DeliveryProof = 5 }

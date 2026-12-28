export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }

export interface OrderSummary {
  id: string; orderNumber: string; customerName: string; status: string; fabricSource: string; fulfilmentType: string
  totalAmount: number; amountPaid: number; quotationStatus: string; createdAtUtc: string; itemCount: number
}
export interface OrderItem {
  id: string; garmentId: string; garmentName: string; quantity: number; measurementSetId: string; measurementVersionId: string | null; measurementStatus: string | null
  fabricName: string | null; fabricBrand?: string | null; itemNumber?: string; hasMeasurements?: boolean; fabricMeters: number; fabricPrice: number; stitchingPrice: number; designPrice: number; lineTotal: number; notes: string | null
}
export interface OrderDetailT {
  summary: OrderSummary; subtotal: number; serviceCharge: number; taxAmount: number; discountAmount: number
  verificationExceptionApproved: boolean; cancellationReason: string | null; holdReason: string | null
  items: OrderItem[]; history: { status: string; atUtc: string; note: string | null }[]; isProvisionalPricing: boolean; addressText: string | null; depositPercent: number; depositAmount: number; discountPercent: number
}
export interface MeasurementValueT {
  code: string; label: string; value: number; unit: string; verificationStatus: string; originalValue: number | null; originalUnit: string | null; reason: string | null; photoId: string | null
}
export interface MeasurementVersionT {
  id: string; measurementSetId: string; garmentId: string; garmentName: string; versionNumber: number; previousVersionId: string | null
  source: string; status: string; isLocked: boolean; createdAtUtc: string; customerAcknowledgedAtUtc: string | null; values: MeasurementValueT[]
}
export interface StaffT { id: string; fullName: string; email: string; phone: string; role: string; isActive: boolean; employeeCode: string | null; serviceArea: string | null; lastLoginUtc: string | null }
export interface TailorT { id: string; fullName: string; serviceArea: string | null; todayVisits: number; maxDailyVisits: number; isAvailable: boolean }
export interface GarmentT { id: string; categoryId: string; categoryName: string; gender: string; code: string; name: string; description: string | null; imageId: string | null; baseStitchingPrice: number; estimatedDays: number; subCategoryId?: string | null; subCategoryName?: string | null }
export interface HandoverT {
  id: string; receiptNumber: string; orderNumber: string; customerName: string; recordedAtUtc: string; recordedBy: string; acknowledged: boolean
  acknowledgedAtUtc: string | null; ackMethod: string | null
  items: { id: string; description: string; quantity: number; unit: string; condition: string; photoId: string | null; acceptedQuantity: number | null; inspectionRemark: string | null }[]
}

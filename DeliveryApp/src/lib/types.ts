export interface Delivery {
  id: string; orderId: string; orderNumber: string; status: 'Assigned' | 'OutForDelivery' | 'Delivered' | 'Failed'; scheduledUtc: string
  customerName: string; customerPhone: string; address: string; postalCode: string | null
  items: { garment: string; quantity: number }[]
  balanceToCollect: number; cashCollected: number; collectedMethod: string | null
  note: string | null; receivedBy: string | null; failureReason: string | null; completedAtUtc: string | null
}

export const STATUS_LABEL: Record<Delivery['status'], string> = { Assigned: 'To pick up', OutForDelivery: 'On the way', Delivered: 'Delivered', Failed: 'Not delivered' }
export const day = (s: string) => new Date(s).toLocaleDateString('en-IN', { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'Asia/Kolkata' })

export const money = (n: number | null | undefined) =>
  new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 }).format(n ?? 0)

export const dateTime = (s?: string | null) =>
  s ? new Date(s.endsWith('Z') ? s : s + 'Z').toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—'

export const date = (s?: string | null) =>
  s ? new Date(s.endsWith('Z') ? s : s + 'Z').toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : '—'

/** "VerificationPending" -> "Verification Pending" */
export const humanize = (s?: string | null) => (s ?? '').replace(/([a-z])([A-Z])/g, '$1 $2')

export const toneFor = (s: string): 'slate' | 'blue' | 'green' | 'amber' | 'red' | 'violet' => {
  if (['Completed', 'Delivered', 'Verified', 'Approved', 'Succeeded', 'Accepted', 'ReadyForCollection', 'Confirmed'].includes(s)) return 'green'
  if (['Cancelled', 'Failed', 'Rejected'].includes(s)) return 'red'
  if (['OnHold', 'NeedsReview', 'ReviewRequired', 'Rework', 'VerificationPending', 'Pending'].includes(s)) return 'amber'
  if (['Cutting', 'Stitching', 'Finishing', 'QualityCheck', 'InProgress', 'Arrived', 'EnRoute', 'OutForDelivery'].includes(s)) return 'violet'
  if (['Quoted', 'AwaitingConfirmation', 'VisitAssigned', 'Assigned', 'Accepted', 'Sent'].includes(s)) return 'blue'
  return 'slate'
}

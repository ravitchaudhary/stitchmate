import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Truck, MapPin, KeyRound } from 'lucide-react'
import { get, post } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { date, dateTime, humanize, money } from '../lib/format'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select, Textarea } from '../components/ui'

interface Ready { orderId: string; orderNumber: string; customer: string; phone: string; address: string | null; balance: number; readySinceUtc: string; fulfilmentType: string }
interface Row { id: string; orderId: string; orderNumber: string; customer: string; agent: string; status: string; scheduledUtc: string; cashCollected: number; failureReason: string | null; receivedBy: string | null; completedAtUtc: string | null; code: string | null }
interface Agent { id: string; fullName: string; phone: string; open: number }

const TONE: Record<string, 'blue' | 'amber' | 'green' | 'red' | 'slate'> = { Assigned: 'blue', OutForDelivery: 'amber', Delivered: 'green', Failed: 'red', Cancelled: 'slate' }
const todayIst = () => new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10)

export default function Deliveries() {
  const { has } = useAuth()
  const canAssign = has('deliveries.assign')
  const { data, isLoading } = useQuery({ queryKey: ['deliveries'], queryFn: () => get<{ ready: Ready[]; deliveries: Row[] }>('/admin/deliveries'), refetchInterval: 20_000 })
  const [assign, setAssign] = useState<Ready | null>(null)
  const [cancel, setCancel] = useState<Row | null>(null)
  if (isLoading || !data) return <Loading />

  return (
    <>
      <PageHeader title="Deliveries" subtitle="Send finished orders to the customer's door. The customer shows a 6-digit code to receive the parcel, and any balance is collected at handover." />

      <Card title={`Ready to send (${data.ready.length})`} pad={false} className="mb-6">
        <DataTable rows={data.ready} rowKey={r => r.orderId} empty={<p className="py-10 text-center text-sm text-slate-500">Nothing is waiting. Orders appear here once they pass quality check.</p>} columns={[
          { header: 'Order', cell: r => <Link to={`/orders/${r.orderId}`} className="font-semibold text-brand-700 hover:underline">{r.orderNumber}</Link> },
          { header: 'Customer', cell: r => <div><p className="font-medium">{r.customer}</p><p className="text-xs text-slate-400">{r.phone}</p></div> },
          { header: 'Address', cell: r => r.address ? <span className="flex max-w-xs items-start gap-1.5 text-slate-600"><MapPin className="mt-0.5 h-3.5 w-3.5 shrink-0 text-slate-400" />{r.address}</span> : <Badge tone="red">No address</Badge> },
          { header: 'To collect', cell: r => r.balance > 0 ? <span className="font-medium text-rose-600">{money(r.balance)}</span> : <Badge tone="green">Paid</Badge> },
          { header: 'Ready since', cell: r => date(r.readySinceUtc), className: 'text-slate-500' },
          { header: 'Customer chose', cell: r => r.fulfilmentType === 'HomeService' ? <Badge tone="blue">Home service</Badge> : <Badge>Collect at shop</Badge> },
          { header: '', cell: r => canAssign && <Button size="sm" variant="primary" disabled={!r.address} onClick={() => setAssign(r)}><Truck className="h-3.5 w-3.5" />Send</Button> },
        ]} />
      </Card>

      <Card title="Deliveries (open, and the last 14 days)" pad={false}>
        <DataTable rows={data.deliveries} rowKey={r => r.id} empty={<p className="py-10 text-center text-sm text-slate-500">No deliveries yet.</p>} columns={[
          { header: 'Order', cell: r => <Link to={`/orders/${r.orderId}`} className="font-semibold text-brand-700 hover:underline">{r.orderNumber}</Link> },
          { header: 'Customer', cell: r => r.customer },
          { header: 'Delivery person', cell: r => r.agent },
          { header: 'Planned', cell: r => date(r.scheduledUtc), className: 'text-slate-500' },
          { header: 'Status', cell: r => <div><Badge tone={TONE[r.status]}>{humanize(r.status)}</Badge>{r.failureReason && <p className="mt-1 max-w-xs text-xs text-slate-500">{r.failureReason}</p>}{r.receivedBy && <p className="mt-1 text-xs text-slate-500">Received by {r.receivedBy}{r.completedAtUtc && ` · ${dateTime(r.completedAtUtc)}`}</p>}</div> },
          { header: 'Collected', cell: r => r.cashCollected > 0 ? money(r.cashCollected) : <span className="text-slate-300">—</span> },
          { header: 'Code', cell: r => r.code ? <span title="Read this to the customer only if they cannot see it in their app" className="inline-flex items-center gap-1 rounded bg-slate-100 px-2 py-0.5 font-mono text-sm"><KeyRound className="h-3 w-3 text-slate-400" />{r.code}</span> : <span className="text-slate-300">—</span> },
          { header: '', cell: r => canAssign && (r.status === 'Assigned' || r.status === 'OutForDelivery') && <Button size="sm" variant="ghost" onClick={() => setCancel(r)}>Cancel</Button> },
        ]} />
      </Card>

      {assign && <AssignDialog order={assign} onClose={() => setAssign(null)} />}
      {cancel && <CancelDialog row={cancel} onClose={() => setCancel(null)} />}
    </>
  )
}

const inv = [['deliveries'], ['orders'], ['order-counts'], ['dashboard']]

function AssignDialog({ order, onClose }: { order: Ready; onClose: () => void }) {
  const agents = useQuery({ queryKey: ['delivery-agents'], queryFn: () => get<Agent[]>('/admin/deliveries/agents') })
  const [agentId, setAgent] = useState('')
  const [day, setDay] = useState(todayIst())
  const [note, setNote] = useState('')
  const save = useAction(() => post('/admin/deliveries/assign', { orderId: order.orderId, agentId, date: day, note: note || null }), { success: 'Sent to the delivery person', invalidate: inv, onDone: onClose })
  return (
    <Modal open title={`Send ${order.orderNumber}`} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" disabled={!agentId} loading={save.isPending} onClick={() => save.mutate()}>Assign delivery</Button></>}>
      <div className="space-y-3">
        <p className="text-sm text-slate-600"><b>{order.customer}</b> · {order.address}{order.balance > 0 && <><br />Collect <b>{money(order.balance)}</b> at the door.</>}</p>
        <Field label="Delivery person">
          <Select value={agentId} onChange={e => setAgent(e.target.value)}>
            <option value="">Select…</option>{agents.data?.map(a => <option key={a.id} value={a.id}>{a.fullName} ({a.open} open)</option>)}
          </Select>
        </Field>
        {agents.data?.length === 0 && <p className="text-sm text-amber-700">There is no delivery person yet. Add one on the Staff page.</p>}
        <Field label="Delivery date"><Input type="date" min={todayIst()} value={day} onChange={e => setDay(e.target.value)} /></Field>
        <Field label="Note for the delivery person (optional)"><Textarea rows={2} maxLength={300} value={note} onChange={e => setNote(e.target.value)} placeholder="e.g. Call before coming" /></Field>
      </div>
    </Modal>
  )
}

function CancelDialog({ row, onClose }: { row: Row; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const save = useAction(() => post(`/admin/deliveries/${row.id}/cancel`, { reason }), { success: 'Delivery cancelled', invalidate: inv, onDone: onClose })
  return (
    <Modal open title={`Cancel delivery of ${row.orderNumber}`} onClose={onClose} footer={<><Button onClick={onClose}>Back</Button><Button variant="danger" disabled={reason.trim().length < 3} loading={save.isPending} onClick={() => save.mutate()}>Cancel delivery</Button></>}>
      <p className="text-sm text-slate-600">The parcel goes back to “ready to send” and disappears from {row.agent}’s app.</p>
      <Field label="Reason"><Textarea value={reason} onChange={e => setReason(e.target.value)} autoFocus /></Field>
    </Modal>
  )
}

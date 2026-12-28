import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, History, Ruler, CalendarPlus, Pause, Ban, Wallet, Factory, ShieldAlert, PackageSearch, Check, Flame, CalendarClock, Printer, StickyNote, Trash2, ArrowRight } from 'lucide-react'
import clsx from 'clsx'
import { api, get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { dateTime, humanize, money } from '../lib/format'
import type { HandoverT, OrderDetailT, OrderItem, StaffT, TailorT } from '../lib/types'
import { Badge, Button, Card, DataTable, Field, Input, KV, Loading, Modal, PageHeader, Select, StatusBadge, Textarea } from '../components/ui'
import { MeasurementHistory } from '../components/MeasurementView'
import { Photo } from '../components/Photo'
import { FLAG_TONE } from './Orders'

interface Overview { customerId: string; customerName: string; customerPhone: string; promisedAtUtc: string | null; isRush: boolean; next: string | null; flags: string[]; notes: { id: string; text: string; author: string; createdAtUtc: string; mine: boolean }[]; canNote: boolean; canSchedule: boolean; money: boolean }
interface Ev { atUtc: string; kind: string; title: string; detail: string | null; by: string | null }
const EV_DOT: Record<string, string> = { status: 'bg-brand-400', payment: 'bg-emerald-500', visit: 'bg-sky-500', production: 'bg-gold-500', quality: 'bg-violet-500', fabric: 'bg-teal-500', note: 'bg-slate-400', change: 'bg-rose-400' }

const PHASES = [
  { label: 'Order', statuses: ['VerificationPending', 'VisitAssigned', 'ReviewRequired'] },
  { label: 'Payment', statuses: ['Verified', 'Quoted', 'AwaitingConfirmation'] },
  { label: 'Measure & fabric', statuses: ['Confirmed', 'FabricPending', 'FabricReceived'] },
  { label: 'Production', statuses: ['Cutting', 'Stitching', 'Finishing', 'QualityCheck', 'Rework'] },
  { label: 'Delivery', statuses: ['ReadyForCollection', 'OutForDelivery', 'Delivered'] },
  { label: 'Done', statuses: ['Completed'] },
]

type Dlg = null | { refund: string } | 'due' | 'rush' | 'visit' | 'hold' | 'cancel' | 'pay' | 'exception' | { produce: OrderItem } | { measure: OrderItem }

export default function OrderDetail() {
  const { id } = useParams()
  const { has } = useAuth()
  const [dlg, setDlg] = useState<Dlg>(null)
  const key = ['order', id]
  const { data: o, isLoading } = useQuery({ queryKey: key, queryFn: () => get<OrderDetailT>(`/orders/${id}`) })
  const { data: handovers } = useQuery({ queryKey: ['handovers', id], queryFn: () => get<HandoverT[]>(`/orders/${id}/handovers`) })
  const { data: payments } = useQuery({ queryKey: ['payments', id], queryFn: () => get<{ id: string; amount: number; method: string; status: string; createdAtUtc: string }[]>(`/orders/${id}/payments`) })
  const { data: ov } = useQuery({ queryKey: ['order-overview', id], queryFn: () => get<Overview>(`/admin/orders/${id}/overview`) })
  const { data: events } = useQuery({ queryKey: ['order-activity', id], queryFn: () => get<Ev[]>(`/admin/orders/${id}/activity`) })
  const [note, setNote] = useState('')
  const inv = [key, ['orders'], ['order-counts'], ['order-overview', id], ['order-activity', id], ['payments', id!], ['dashboard']]
  const addNote = useAction(() => post(`/admin/orders/${id}/notes`, { text: note }), { success: 'Note added', invalidate: inv, onDone: () => setNote('') })
  const delNote = useAction((nid: string) => api.delete(`/admin/orders/${id}/notes/${nid}`), { success: 'Note removed', invalidate: inv })
  const setDue = useAction((b: { date: string; reason: string }) => put(`/admin/orders/${id}/due-date`, b), { success: 'Promised date updated', invalidate: inv, onDone: () => setDlg(null) })
  const setRush = useAction((b: { rush: boolean; reason: string }) => put(`/admin/orders/${id}/rush`, b), { success: 'Updated', invalidate: inv, onDone: () => setDlg(null) })
  const act = useAction((p: { path: string; body?: unknown }) => post(`/orders/${id}/${p.path}`, p.body), { success: 'Updated', invalidate: inv, onDone: () => setDlg(null) })

  const refund = useAction((p: { id: string; reason: string }) => post(`/admin/payments/${p.id}/refund`, { reason: p.reason }), { success: 'Refund issued', invalidate: inv, onDone: () => setDlg(null) })

  if (isLoading || !o) return <Loading />
  const s = o.summary
  const phase = PHASES.findIndex(p => p.statuses.includes(s.status))
  const mgr = has('orders.quote', 'orders.payment', 'orders.status', 'orders.cancel', 'orders.override', 'visits.assign', 'production.assign')
  const closed = ['Completed', 'Cancelled'].includes(s.status)
  // The customer pays first; then a field person is assigned only to verify the measurements.
  const unverified = o.items.some(i => !['Verified', 'Approved'].includes(i.measurementStatus ?? ''))
  const canAssign = has('visits.assign') && ['Confirmed', 'FabricPending'].includes(s.status) && unverified
  const nextStatuses: Record<string, string[]> = {
    Confirmed: ['FabricPending', 'FabricReceived'], FabricPending: ['FabricReceived'], ReadyForCollection: ['Completed'],
    /* 'out for delivery' and 'delivered' are set by the Delivery app */ Delivered: ['Completed'], OnHold: ['Confirmed'],
  }
  const balance = s.totalAmount - s.amountPaid

  return (
    <>
      <Link to="/orders" className="mb-3 inline-flex items-center gap-1.5 text-sm text-slate-500 hover:text-brand-700"><ArrowLeft className="h-4 w-4" />All orders</Link>
      <PageHeader title={s.orderNumber} subtitle={<>{ov ? <Link to={`/customers/${ov.customerId}`} className="font-medium text-brand-700 hover:underline">{s.customerName}</Link> : s.customerName}{` · ${humanize(s.fabricSource)} · ${humanize(s.fulfilmentType)}`}</>} actions={<>{ov?.isRush && <Badge tone="violet"><Flame className="mr-1 inline h-3 w-3" />Rush</Badge>}<StatusBadge status={s.status} /><Button size="sm" className="print:hidden" onClick={() => window.print()}><Printer className="h-3.5 w-3.5" />Print</Button>{has('audit.view') && <Link to={`/audit?entity=StitchingOrder&entityId=${s.id}`} className="btn btn-secondary btn-sm"><History className="h-3.5 w-3.5" />Audit history</Link>}</>} />

      {!closed && (
        <ol className="mb-6 grid grid-cols-6 gap-1 text-center text-xs font-medium">
          {PHASES.map((p, i) => (
            <li key={p.label} className="space-y-2">
              <div className={clsx('h-1.5 rounded-full', i < phase ? 'bg-brand-600' : i === phase ? 'bg-gold-500' : 'bg-slate-200')} />
              <span className={clsx(i <= phase ? 'text-brand-800' : 'text-slate-400')}>{p.label}</span>
            </li>
          ))}
        </ol>
      )}
      {ov && !closed && (ov.next || ov.promisedAtUtc || ov.flags.length > 0) && (
        <div className="mb-5 flex flex-wrap items-center gap-x-6 gap-y-2 rounded-xl border border-brand-100 bg-brand-50/60 px-5 py-3">
          {ov.next && <p className="flex items-center gap-2 text-sm text-brand-900"><ArrowRight className="h-4 w-4 text-brand-500" /><span className="text-xs font-semibold uppercase tracking-wide text-brand-600">Next</span><b>{ov.next}</b></p>}
          {ov.promisedAtUtc && <p className="flex items-center gap-2 text-sm text-slate-700"><CalendarClock className="h-4 w-4 text-slate-400" />Promised <b className={ov.flags.includes('Overdue') ? 'text-rose-600' : ''}>{new Date(ov.promisedAtUtc).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Kolkata' })}</b></p>}
          <div className="flex flex-wrap gap-1">{ov.flags.map(f => <Badge key={f} tone={FLAG_TONE[f]}>{f}</Badge>)}</div>
        </div>
      )}
      {o.isProvisionalPricing && s.status !== 'Completed' && ['VerificationPending', 'VisitAssigned', 'ReviewRequired'].includes(s.status) &&
        <div className="mb-5 rounded-lg bg-amber-50 px-4 py-3 text-sm text-amber-800 ring-1 ring-amber-200">Fabric figures are <b>provisional</b> — based on unverified customer measurements. The price is worked out automatically once the measurements are verified.</div>}
      {s.status === 'AwaitingConfirmation' && <div className="mb-5 rounded-lg bg-sky-50 px-4 py-3 text-sm text-sky-800 ring-1 ring-sky-200">Waiting for the customer to pay. A field person can be assigned once the deposit is paid.</div>}
      {s.status === 'OnHold' && <div className="mb-5 rounded-lg bg-amber-50 px-4 py-3 text-sm text-amber-800 ring-1 ring-amber-200"><b>On hold:</b> {o.holdReason}</div>}
      {s.status === 'Cancelled' && <div className="mb-5 rounded-lg bg-rose-50 px-4 py-3 text-sm text-rose-700 ring-1 ring-rose-200"><b>Cancelled:</b> {o.cancellationReason}</div>}

      <div className="grid gap-6 xl:grid-cols-3">
        <div className="space-y-6 xl:col-span-2">
          <Card title="Garments" pad={false}>
            <DataTable rows={o.items} rowKey={i => i.id} columns={[
              { header: 'Garment', cell: i => <div><p className="font-medium">{i.itemNumber && <span className="mr-1.5 text-xs font-semibold text-slate-400">{i.itemNumber}</span>}{i.garmentName} <span className="text-slate-400">× {i.quantity}</span></p><p className="text-xs text-slate-400">{i.fabricName ? <>{i.fabricBrand && <span className="font-semibold text-slate-500">{i.fabricBrand} · </span>}{i.fabricName}</> : 'Customer fabric'}</p></div> },
              { header: 'Measurements', cell: i => <div className="flex items-center gap-2"><StatusBadge status={i.measurementStatus ?? 'Pending'} />{i.hasMeasurements === false && !['Verified', 'Approved'].includes(i.measurementStatus ?? '') && <span className="text-xs text-amber-600">Field person to measure</span>}<Button size="sm" variant="ghost" onClick={() => setDlg({ measure: i })}><Ruler className="h-3.5 w-3.5" />View</Button></div> },
              { header: 'Fabric', cell: i => i.fabricMeters ? `${i.fabricMeters} m` : '—' },
              { header: 'Total', cell: i => i.lineTotal ? money(i.lineTotal) : '—', className: 'font-medium' },
              { header: '', cell: i => has('production.assign') && ['Confirmed', 'FabricReceived', 'FabricPending', 'Rework'].includes(s.status) ? <Button size="sm" onClick={() => setDlg({ produce: i })}><Factory className="h-3.5 w-3.5" />Production</Button> : null },
            ]} />
          </Card>

          <div className="grid gap-6 md:grid-cols-2">
            <Card title="Pricing">
              {s.totalAmount === 0 ? <p className="text-sm text-slate-500">No price yet. It is worked out automatically once the tailor has verified the measurements.</p> : (
                <dl className="space-y-2 text-sm">
                  <div className="flex justify-between"><dt className="text-slate-500">Subtotal</dt><dd>{o.discountAmount > 0 ? <span>{money(o.subtotal - o.discountAmount)} <s className="ml-1 text-slate-400">{money(o.subtotal)}</s> <span className="ml-1 text-xs font-semibold text-emerald-600">{Math.round(o.discountPercent * 100) / 100}% off</span></span> : money(o.subtotal)}</dd></div>
                  {[['Service charge', o.serviceCharge], ['Tax', o.taxAmount]].map(([l, v]) => <div key={l as string} className="flex justify-between"><dt className="text-slate-500">{l}</dt><dd>{money(v as number)}</dd></div>)}
                  <div className="flex justify-between border-t border-slate-200 pt-2 text-base font-semibold"><dt>Total</dt><dd>{money(s.totalAmount)}</dd></div>
                  <div className="flex justify-between text-emerald-700"><dt>Paid</dt><dd>{money(s.amountPaid)}</dd></div>
                  <div className="flex justify-between font-medium text-rose-600"><dt>Balance</dt><dd>{money(balance)}</dd></div>
                </dl>
              )}
            </Card>
            <Card title="Details">
              <dl className="grid grid-cols-2 gap-4">
                <KV label="Created">{dateTime(s.createdAtUtc)}</KV>
                <KV label="Address">{o.addressText ?? <span className="text-slate-400">Shop service</span>}</KV>
                <KV label="Exception">{o.verificationExceptionApproved ? <Badge tone="amber">Approved</Badge> : '—'}</KV>
              </dl>
            </Card>
          </div>

          {!!handovers?.length && (
            <Card title="Fabric handover">
              {handovers.map(h => <HandoverCard key={h.id} h={h} canInspect={has('fabric.manage')} orderId={id!} />)}
            </Card>
          )}
          {!!payments?.length && (
            <Card title="Payments" pad={false}>
              <DataTable rows={payments} rowKey={p => p.id} columns={[
                { header: 'Date', cell: p => dateTime(p.createdAtUtc) }, { header: 'Method', cell: p => p.method }, { header: 'Amount', cell: p => money(p.amount), className: 'font-medium' }, { header: 'Status', cell: p => <StatusBadge status={p.status} /> },
                { header: '', cell: p => has('payments.refund') && p.status === 'Succeeded' && phase < 3 ? <Button size="sm" variant="ghost" onClick={() => setDlg({ refund: p.id })}>Refund</Button> : null }]} />
            </Card>
          )}
        </div>

        <div className="space-y-6">
          {!closed && mgr && (
            <Card title="Actions">
              <div className="grid gap-2">
                {canAssign && <Button variant="primary" onClick={() => setDlg('visit')}><CalendarPlus className="h-4 w-4" />Assign field person</Button>}
                {has('orders.payment') && balance > 0 && s.totalAmount > 0 && (s.quotationStatus === 'Accepted' || phase >= 2) && <Button onClick={() => setDlg('pay')}><Wallet className="h-4 w-4" />{phase >= 2 ? 'Record payment' : 'Record deposit'}</Button>}
                {s.status === 'ReadyForCollection' && has('deliveries.assign') && <Link to="/deliveries" className="btn btn-primary">Send with a delivery person</Link>}
                {has('orders.status') && (nextStatuses[s.status] ?? []).map(n => <Button key={n} onClick={() => act.mutate({ path: 'status', body: { status: n } })} loading={act.isPending}><Check className="h-4 w-4" />Mark {humanize(n)}</Button>)}
                {has('orders.status') && s.status !== 'OnHold' && phase >= 2 && <Button onClick={() => setDlg('hold')}><Pause className="h-4 w-4" />Put on hold</Button>}
                {has('orders.override') && !o.verificationExceptionApproved && phase < 3 && <Button onClick={() => setDlg('exception')}><ShieldAlert className="h-4 w-4" />Approve verification exception</Button>}
                {ov?.canSchedule && <Button onClick={() => setDlg('rush')}><Flame className="h-4 w-4" />{ov.isRush ? 'Remove rush flag' : 'Mark as rush'}</Button>}
                {ov?.canSchedule && ov.promisedAtUtc && <Button onClick={() => setDlg('due')}><CalendarClock className="h-4 w-4" />Change promised date</Button>}
                {has('orders.cancel') && <Button variant="danger" onClick={() => setDlg('cancel')}><Ban className="h-4 w-4" />Cancel order</Button>}
              </div>
            </Card>
          )}
          {ov && (
            <Card title={<span className="flex items-center gap-2"><StickyNote className="h-4 w-4 text-slate-400" />Staff notes</span>} className="print:hidden">
              {ov.notes.length === 0 && !ov.canNote && <p className="text-sm text-slate-400">No notes.</p>}
              <ul className="space-y-3">{ov.notes.map(n => (
                <li key={n.id} className="group flex items-start justify-between gap-2 rounded-lg bg-slate-50 p-3">
                  <div className="min-w-0"><p className="whitespace-pre-wrap break-words text-sm text-slate-800">{n.text}</p><p className="mt-1 text-xs text-slate-400">{n.author}{n.mine && ' (you)'} · {dateTime(n.createdAtUtc)}</p></div>
                  {ov.canNote && (n.mine || ov.canSchedule) && <button aria-label="Remove note" onClick={() => confirm('Remove this note?') && delNote.mutate(n.id)} className="rounded p-1 text-slate-300 opacity-0 transition hover:text-rose-600 group-hover:opacity-100 focus:opacity-100"><Trash2 className="h-3.5 w-3.5" /></button>}
                </li>))}</ul>
              {ov.canNote && (
                <div className={ov.notes.length ? 'mt-3' : ''}>
                  <Textarea rows={2} value={note} onChange={e => setNote(e.target.value)} placeholder="Private note for the team…" maxLength={1000} />
                  <Button className="mt-2" size="sm" disabled={note.trim().length < 2} loading={addNote.isPending} onClick={() => addNote.mutate()}>Add note</Button>
                </div>
              )}
            </Card>
          )}
          <Card title="Activity">
            <ol className="relative space-y-5 border-l border-slate-200 pl-5">
              {(events ?? []).map((e, i) => (
                <li key={i} className="relative">
                  <span className={clsx('absolute -left-[27px] top-1 h-3 w-3 rounded-full ring-4 ring-white', EV_DOT[e.kind] ?? 'bg-slate-300')} />
                  <p className="text-sm font-medium text-slate-800">{e.title}</p>
                  {e.detail && <p className="text-xs text-slate-500">{e.detail}</p>}
                  <p className="text-xs text-slate-400">{dateTime(e.atUtc)}{e.by && ` · ${e.by}`}</p>
                </li>
              ))}
              {!events && <li className="text-sm text-slate-400">Loading…</li>}
            </ol>
          </Card>
        </div>
      </div>

      {dlg === 'rush' && ov && <ReasonDialog title={ov.isRush ? 'Remove rush flag' : 'Mark as rush'} busy={setRush.isPending} onClose={() => setDlg(null)} hint={ov.isRush ? undefined : 'Rush orders are flagged and sorted to the top of the order board.'} onSubmit={reason => setRush.mutate({ rush: !ov.isRush, reason })} />}
      {dlg === 'due' && ov && <DueDialog current={ov.promisedAtUtc} busy={setDue.isPending} onClose={() => setDlg(null)} onSubmit={b => setDue.mutate(b)} />}
      {dlg === 'visit' && <VisitDialog orderId={s.id} onClose={() => setDlg(null)} inv={inv} />}
      {(dlg === 'hold' || dlg === 'cancel' || dlg === 'exception') && (
        <ReasonDialog title={dlg === 'hold' ? 'Put order on hold' : dlg === 'cancel' ? 'Cancel order' : 'Approve verification exception'} danger={dlg === 'cancel'} busy={act.isPending} onClose={() => setDlg(null)}
          hint={dlg === 'exception' ? 'Prices the order and allows payment and production without verified measurements. This is audited.' : dlg === 'cancel' ? 'This releases reserved fabric and closes open visits.' : undefined}
          onSubmit={reason => dlg === 'hold' ? act.mutate({ path: 'status', body: { status: 'OnHold', note: reason } }) : dlg === 'cancel' ? act.mutate({ path: 'cancel', body: { reason } }) : act.mutate({ path: 'verification-exception', body: { reason } })} />
      )}
      {dlg && typeof dlg === 'object' && 'refund' in dlg && (
        <ReasonDialog title="Refund payment" danger busy={refund.isPending} onClose={() => setDlg(null)}
          hint="The full payment is returned to the customer through the payment gateway. Not possible once production has started."
          onSubmit={reason => refund.mutate({ id: dlg.refund, reason })} />
      )}
      {dlg === 'pay' && <PayDialog balance={balance} depositPercent={o.depositPercent} busy={act.isPending} onClose={() => setDlg(null)} onSubmit={b => act.mutate({ path: 'pay', body: b })} />}
      {dlg && typeof dlg === 'object' && 'produce' in dlg && <ProduceDialog item={dlg.produce} onClose={() => setDlg(null)} inv={inv} />}
      {dlg && typeof dlg === 'object' && 'measure' in dlg && (
        <Modal open wide title={`Measurements — ${dlg.measure.garmentName}`} onClose={() => setDlg(null)}>
          <MeasurementHistory setId={dlg.measure.measurementSetId} initialVersionId={dlg.measure.measurementVersionId ?? undefined} />
        </Modal>
      )}
    </>
  )
}

function HandoverCard({ h, canInspect, orderId }: { h: HandoverT; canInspect: boolean; orderId: string }) {
  const [acc, setAcc] = useState<Record<string, string>>({})
  const save = useAction(() => post(`/fabric-handovers/${h.id}/inspect`, h.items.map(i => ({ itemId: i.id, acceptedQuantity: Number(acc[i.id] ?? i.quantity), remark: null }))), { success: 'Inspection saved', invalidate: [['handovers', orderId]] })
  const inspected = h.items.every(i => i.acceptedQuantity != null)
  return (
    <div className="rounded-xl border border-slate-200 p-4">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <div><p className="font-semibold">{h.receiptNumber}</p><p className="text-xs text-slate-500">Collected by {h.recordedBy} · {dateTime(h.recordedAtUtc)}</p></div>
        {h.acknowledged ? <Badge tone="green">Customer acknowledged ({h.ackMethod})</Badge> : <Badge tone="amber">Awaiting acknowledgement</Badge>}
      </div>
      <table className="w-full text-sm">
        <thead className="text-xs uppercase text-slate-400"><tr><th className="py-1 text-left">Item</th><th className="text-left">Condition</th><th className="text-left">Received</th><th className="text-left">Accepted</th></tr></thead>
        <tbody>{h.items.map(i => (
          <tr key={i.id} className="border-t border-slate-100"><td className="py-2"><span className="flex items-center gap-3">{i.photoId && <Photo id={i.photoId} size={44} />}{i.description}</span></td><td>{i.condition}</td><td>{i.quantity} {i.unit}</td>
            <td>{inspected || !canInspect ? (i.acceptedQuantity != null ? `${i.acceptedQuantity} ${i.unit}` : '—') : <Input className="!w-24 !py-1" type="number" step="0.1" defaultValue={i.quantity} onChange={e => setAcc(a => ({ ...a, [i.id]: e.target.value }))} />}</td></tr>))}
        </tbody>
      </table>
      {canInspect && !inspected && <Button className="mt-3" size="sm" variant="primary" loading={save.isPending} onClick={() => save.mutate()}><PackageSearch className="h-4 w-4" />Record inspection</Button>}
    </div>
  )
}

function VisitDialog({ orderId, onClose, inv }: { orderId: string; onClose: () => void; inv: (string | undefined)[][] }) {
  const tomorrow = new Date(Date.now() + 86400000).toISOString().slice(0, 10)
  const [day, setDay] = useState(tomorrow)
  const [time, setTime] = useState('10:00')
  const [dur, setDur] = useState('60')
  const [tailor, setTailor] = useState('')
  const { data } = useQuery({ queryKey: ['tailors', day], queryFn: () => get<TailorT[]>('/admin/tailors', { day }) })
  const m = useAction(() => {
    const start = new Date(`${day}T${time}:00`)
    return post('/admin/visits/assign', { orderId, assistantTailorId: tailor, scheduledStartUtc: start.toISOString(), scheduledEndUtc: new Date(start.getTime() + Number(dur) * 60000).toISOString() })
  }, { success: 'Visit assigned', invalidate: [...inv, ['visits']], onDone: onClose })
  return (
    <Modal open title="Assign field visit" onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" disabled={!tailor} loading={m.isPending} onClick={() => m.mutate()}>Assign</Button></>}>
      <div className="grid grid-cols-3 gap-3">
        <Field label="Date"><Input type="date" min={tomorrow} value={day} onChange={e => setDay(e.target.value)} /></Field>
        <Field label="Start"><Input type="time" value={time} onChange={e => setTime(e.target.value)} /></Field>
        <Field label="Minutes"><Input type="number" min={15} step={15} value={dur} onChange={e => setDur(e.target.value)} /></Field>
      </div>
      <Field label="Assistant tailor">
        <div className="space-y-2">
          {data?.map(t => (
            <label key={t.id} className={clsx('flex cursor-pointer items-center justify-between rounded-lg border p-3 text-sm transition', tailor === t.id ? 'border-brand-500 bg-brand-50' : 'border-slate-200 hover:bg-slate-50', (!t.isAvailable || t.todayVisits >= t.maxDailyVisits) && 'opacity-50')}>
              <span className="flex items-center gap-3"><input type="radio" name="t" disabled={!t.isAvailable || t.todayVisits >= t.maxDailyVisits} checked={tailor === t.id} onChange={() => setTailor(t.id)} /><span><b>{t.fullName}</b><br /><span className="text-xs text-slate-500">{t.serviceArea ?? 'All areas'}</span></span></span>
              <Badge tone={t.todayVisits >= t.maxDailyVisits ? 'red' : 'blue'}>{t.todayVisits}/{t.maxDailyVisits} visits</Badge>
            </label>
          ))}
        </div>
      </Field>
    </Modal>
  )
}

function ReasonDialog({ title, hint, danger, onClose, onSubmit, busy }: { title: string; hint?: string; danger?: boolean; onClose: () => void; onSubmit: (r: string) => void; busy: boolean }) {
  const [r, setR] = useState('')
  return (
    <Modal open title={title} onClose={onClose} footer={<><Button onClick={onClose}>Back</Button><Button variant={danger ? 'danger' : 'primary'} disabled={r.trim().length < 3} loading={busy} onClick={() => onSubmit(r.trim())}>Confirm</Button></>}>
      {hint && <p className="text-sm text-slate-600">{hint}</p>}
      <Field label="Reason (required)"><Textarea value={r} onChange={e => setR(e.target.value)} autoFocus /></Field>
    </Modal>
  )
}

function PayDialog({ balance, depositPercent, onClose, onSubmit, busy }: { balance: number; depositPercent: number; onClose: () => void; onSubmit: (b: object) => void; busy: boolean }) {
  const [amount, setAmount] = useState(String(balance))
  const [method, setMethod] = useState('Cash')
  const [key] = useState(() => crypto.randomUUID())
  return (
    <Modal open title="Record payment" onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={busy} onClick={() => onSubmit({ amount: Number(amount), method, idempotencyKey: key })}>Record</Button></>}>
      <p className="text-sm text-slate-600">Outstanding balance: <b>{money(balance)}</b>. A minimum {depositPercent}% deposit confirms the order.</p>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Amount (₹)"><Input type="number" min={1} max={balance} value={amount} onChange={e => setAmount(e.target.value)} /></Field>
        <Field label="Method"><Select value={method} onChange={e => setMethod(e.target.value)}><option>Cash</option><option>Card</option><option>Upi</option></Select></Field>
      </div>
    </Modal>
  )
}

function ProduceDialog({ item, onClose, inv }: { item: OrderItem; onClose: () => void; inv: (string | undefined)[][] }) {
  const { data } = useQuery({ queryKey: ['prodtailors'], queryFn: () => get<StaffT[]>('/admin/production-tailors') })
  const [tailor, setTailor] = useState('')
  const [instr, setInstr] = useState('')
  const m = useAction(() => post('/production/tasks', { orderItemId: item.id, productionTailorId: tailor, instructions: instr || null }), { success: 'Sent to production', invalidate: [...inv, ['tasks']], onDone: onClose })
  return (
    <Modal open title={`Production — ${item.garmentName}`} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" disabled={!tailor} loading={m.isPending} onClick={() => m.mutate()}>Assign</Button></>}>
      <Field label="Production tailor"><Select value={tailor} onChange={e => setTailor(e.target.value)}><option value="">Select…</option>{data?.map(t => <option key={t.id} value={t.id}>{t.fullName}</option>)}</Select></Field>
      <Field label="Special instructions"><Textarea value={instr} onChange={e => setInstr(e.target.value)} /></Field>
    </Modal>
  )
}

function DueDialog({ current, onClose, onSubmit, busy }: { current: string | null; onClose: () => void; onSubmit: (b: { date: string; reason: string }) => void; busy: boolean }) {
  const today = new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10)
  const [d, setD] = useState(current ? new Date(new Date(current).getTime() + 330 * 60000).toISOString().slice(0, 10) : today)
  const [r, setR] = useState('')
  return (
    <Modal open title="Change promised date" onClose={onClose} footer={<><Button onClick={onClose}>Back</Button><Button variant="primary" disabled={r.trim().length < 3 || d < today} loading={busy} onClick={() => onSubmit({ date: d, reason: r.trim() })}>Save</Button></>}>
      <p className="text-sm text-slate-600">This is the date promised to the customer. Tell the customer if you move it; the change is recorded in the audit log.</p>
      <Field label="New date"><Input type="date" min={today} value={d} onChange={e => setD(e.target.value)} /></Field>
      <Field label="Reason (required)"><Textarea value={r} onChange={e => setR(e.target.value)} autoFocus /></Field>
    </Modal>
  )
}

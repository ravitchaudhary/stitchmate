import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, Ban, Download, LogOut, MapPin, Pencil, Phone, Mail, ShieldCheck, StickyNote, Trash2, UserCheck } from 'lucide-react'
import clsx from 'clsx'
import { api, get, post, put } from '../lib/api'
import { download } from '../lib/download'
import { useAction } from '../lib/hooks'
import { useAuth } from '../lib/auth'
import { date, dateTime, humanize, money } from '../lib/format'
import { Badge, Button, Card, Empty, Field, Input, Loading, Modal, PageHeader, StatusBadge, Tabs, Textarea } from '../components/ui'
import { TAG_TONE, initials } from './Customers'

interface Detail {
  id: string; userId: string; fullName: string; email: string; phone: string; gender: string | null; isActive: boolean; joinedAtUtc: string; lastLoginUtc: string | null
  consentGiven: boolean; consentAtUtc: string | null; pushEnabled: boolean; smsEnabled: boolean
  orders: number; openOrders: number; cancelledOrders: number; lifetimeValue: number | null; averageOrder: number | null; outstanding: number | null
  firstOrderAtUtc: string | null; lastOrderAtUtc: string | null; tags: string[]
  addresses: { id: string; label: string; line1: string; line2: string | null; city: string; state: string; postalCode: string; area: string | null; isDefault: boolean }[]
  profiles: { id: string; name: string; relationship: string | null; gender: string; garments: number; latestStatus: string | null; latestAtUtc: string | null }[]
  recentOrders: { id: string; orderNumber: string; status: string; items: number; total: number | null; paid: number | null; createdAtUtc: string }[]
  notes: { id: string; text: string; author: string; createdAtUtc: string; mine: boolean }[]
  events: { atUtc: string; kind: string; text: string; by: string | null; reason: string | null }[]
  canManage: boolean; canExport: boolean
}

function Stat({ label, value, hint }: { label: string; value: React.ReactNode; hint?: string }) {
  return <div className="card p-4"><p className="text-xs font-medium uppercase tracking-wide text-slate-500">{label}</p><p className="mt-1 text-xl font-semibold text-slate-900">{value}</p>{hint && <p className="mt-0.5 text-xs text-slate-400">{hint}</p>}</div>
}

export default function CustomerDetail() {
  const { id } = useParams()
  const nav = useNavigate()
  const { has } = useAuth()
  const { data: c, isLoading, error } = useQuery({ queryKey: ['customer', id], queryFn: () => get<Detail>(`/admin/customers/${id}`), retry: false })
  const [tab, setTab] = useState<'overview' | 'orders' | 'notes' | 'activity'>('overview')
  const [dlg, setDlg] = useState<null | 'edit' | 'active'>(null)
  const [f, setF] = useState({ fullName: '', phone: '', email: '', reason: '' })
  const [reason, setReason] = useState('')
  const [note, setNote] = useState('')
  useEffect(() => { if (c && dlg === 'edit') setF({ fullName: c.fullName, phone: c.phone, email: c.email, reason: '' }) }, [dlg]) // eslint-disable-line react-hooks/exhaustive-deps

  const inv = [['customer', id], ['customers'], ['customer-counts'], ['audit']] as (string | undefined)[][]
  const save = useAction(() => put(`/admin/customers/${id}`, f), { success: 'Details updated', invalidate: inv, onDone: () => setDlg(null) })
  const toggle = useAction(() => post(`/admin/customers/${id}/active`, { active: !c!.isActive, reason }), { success: 'Done', invalidate: inv, onDone: () => { setDlg(null); setReason('') } })
  const signOut = useAction(() => post(`/admin/customers/${id}/sign-out`), { success: 'Signed out of every device', invalidate: inv })
  const addNote = useAction(() => post(`/admin/customers/${id}/notes`, { text: note }), { success: 'Note added', invalidate: inv, onDone: () => setNote('') })
  const delNote = useAction((noteId: string) => api.delete(`/admin/customers/${id}/notes/${noteId}`), { success: 'Note removed', invalidate: inv })

  if (isLoading) return <Loading />
  if (error || !c) return <Card><Empty title="Customer not found" hint="They may have been removed, or you may not have access." action={<Button onClick={() => nav('/customers')}>Back to customers</Button>} /></Card>

  const editOk = f.fullName.trim().length >= 2 && f.phone.trim().length >= 7 && /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(f.email.trim()) && f.reason.trim().length >= 3 && (f.fullName !== c.fullName || f.phone !== c.phone || f.email !== c.email)

  return (
    <>
      <Link to="/customers" className="mb-3 inline-flex items-center gap-1 text-sm text-slate-500 hover:text-brand-700"><ArrowLeft className="h-4 w-4" />All customers</Link>
      <PageHeader title={c.fullName} subtitle={`Customer since ${date(c.joinedAtUtc)}`}
        actions={<div className="flex flex-wrap gap-2">
          {c.canManage && <Button onClick={() => setDlg('edit')}><Pencil className="h-4 w-4" />Edit details</Button>}
          {c.canManage && <Button onClick={() => confirm(`Sign ${c.fullName} out of every device?`) && signOut.mutate()} loading={signOut.isPending}><LogOut className="h-4 w-4" />Sign out</Button>}
          {c.canExport && <Button onClick={() => download(`/admin/customers/${id}/export`)}><Download className="h-4 w-4" />Export data</Button>}
          {c.canManage && <Button variant={c.isActive ? 'danger' : 'primary'} onClick={() => { setReason(''); setDlg('active') }}>{c.isActive ? <><Ban className="h-4 w-4" />Disable account</> : <><UserCheck className="h-4 w-4" />Re-enable account</>}</Button>}
        </div>} />

      <div className="card mb-6 flex flex-wrap items-center gap-5 p-5">
        <div className={clsx('grid h-16 w-16 place-items-center rounded-full text-xl font-semibold', c.isActive ? 'bg-brand-100 text-brand-700' : 'bg-slate-100 text-slate-400')}>{initials(c.fullName)}</div>
        <div className="min-w-0 flex-1 space-y-1">
          <div className="flex flex-wrap items-center gap-2">{c.tags.length === 0 ? <Badge tone="green">Active</Badge> : c.tags.map(t => <Badge key={t} tone={TAG_TONE[t]}>{t}</Badge>)}</div>
          <p className="flex items-center gap-2 text-sm text-slate-600"><Mail className="h-4 w-4 text-slate-400" />{c.email}</p>
          <p className="flex items-center gap-2 text-sm text-slate-600"><Phone className="h-4 w-4 text-slate-400" />{c.phone}</p>
        </div>
        <p className="text-xs text-slate-400">Last signed in {dateTime(c.lastLoginUtc)}</p>
      </div>
      {!c.isActive && <div role="status" className="mb-6 rounded-lg bg-rose-50 px-4 py-3 text-sm text-rose-700 ring-1 ring-rose-200">This account is disabled. The customer cannot sign in or use the app. Existing orders are unaffected.</div>}

      <div className="mb-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-6">
        <Stat label="Orders" value={c.orders} hint={c.openOrders ? `${c.openOrders} open` : c.cancelledOrders ? `${c.cancelledOrders} cancelled` : undefined} />
        {c.lifetimeValue !== null && <Stat label="Lifetime value" value={money(c.lifetimeValue)} hint="confirmed orders" />}
        {c.averageOrder !== null && <Stat label="Average order" value={money(c.averageOrder)} />}
        {c.outstanding !== null && <Stat label="Balance due" value={money(c.outstanding)} hint="on open orders" />}
        <Stat label="First order" value={c.firstOrderAtUtc ? date(c.firstOrderAtUtc) : '—'} />
        <Stat label="Latest order" value={c.lastOrderAtUtc ? date(c.lastOrderAtUtc) : '—'} />
      </div>

      <Tabs tabs={[{ id: 'overview', label: 'Overview' }, { id: 'orders', label: 'Orders', count: c.orders }, { id: 'notes', label: 'Staff notes', count: c.notes.length }, { id: 'activity', label: 'Activity' }]} value={tab} onChange={setTab} />

      {tab === 'overview' && (
        <div className="grid gap-6 lg:grid-cols-2">
          <Card title={<span className="flex items-center gap-2"><MapPin className="h-4 w-4 text-slate-400" />Addresses</span>}>
            {c.addresses.length === 0 ? <p className="text-sm text-slate-400">No saved addresses.</p> : (
              <ul className="space-y-3">{c.addresses.map(a => (
                <li key={a.id} className="rounded-lg border border-slate-200 p-3 text-sm">
                  <p className="flex items-center gap-2 font-medium text-slate-800">{a.label}{a.isDefault && <Badge tone="blue">Default</Badge>}{a.area && <span className="text-xs font-normal text-slate-400">· {a.area}</span>}</p>
                  <p className="mt-1 text-slate-600">{[a.line1, a.line2, a.city, a.state, a.postalCode].filter(Boolean).join(', ')}</p>
                </li>))}</ul>
            )}
          </Card>
          <Card title="Measurement profiles">
            {c.profiles.length === 0 ? <p className="text-sm text-slate-400">No profiles yet.</p> : (
              <ul className="divide-y divide-slate-100">{c.profiles.map(p => (
                <li key={p.id} className="flex items-center justify-between gap-3 py-2.5 text-sm">
                  <div><p className="font-medium text-slate-800">{p.name}{p.relationship && <span className="font-normal text-slate-400"> · {p.relationship}</span>}</p><p className="text-xs text-slate-400">{p.garments} garment{p.garments === 1 ? '' : 's'} measured{p.latestAtUtc && ` · latest ${date(p.latestAtUtc)}`}</p></div>
                  {p.latestStatus && <StatusBadge status={p.latestStatus} />}
                </li>))}</ul>
            )}
            <p className="mt-3 text-xs text-slate-400">Measurement values are only shown within an order.</p>
          </Card>
          <Card title={<span className="flex items-center gap-2"><ShieldCheck className="h-4 w-4 text-slate-400" />Privacy & preferences</span>}>
            <dl className="space-y-2 text-sm">
              <div className="flex justify-between"><dt className="text-slate-500">Measurement data consent</dt><dd>{c.consentGiven ? <Badge tone="green">Given {c.consentAtUtc ? date(c.consentAtUtc) : ''}</Badge> : <Badge tone="amber">Not given</Badge>}</dd></div>
              <div className="flex justify-between"><dt className="text-slate-500">Push notifications</dt><dd>{c.pushEnabled ? 'On' : 'Off'}</dd></div>
              <div className="flex justify-between"><dt className="text-slate-500">SMS</dt><dd>{c.smsEnabled ? 'On' : 'Off'}</dd></div>
              {c.gender && <div className="flex justify-between"><dt className="text-slate-500">Gender</dt><dd>{humanize(c.gender)}</dd></div>}
            </dl>
          </Card>
          <Card title="Latest orders" actions={has('orders.view') && c.orders > 0 && <Link to={`/orders?customerId=${c.id}`} className="text-xs font-medium text-brand-600 hover:underline">All orders →</Link>}>
            {c.recentOrders.length === 0 ? <p className="text-sm text-slate-400">No orders yet.</p> : <OrderList orders={c.recentOrders.slice(0, 4)} />}
          </Card>
        </div>
      )}

      {tab === 'orders' && <Card pad={false}>{c.recentOrders.length === 0 ? <div className="p-8"><Empty title="No orders yet" /></div> : <div className="px-5 py-2"><OrderList orders={c.recentOrders} /></div>}{c.orders > c.recentOrders.length && <p className="border-t border-slate-100 px-5 py-3 text-xs text-slate-400">Showing the latest {c.recentOrders.length} of {c.orders}. <Link className="text-brand-600 hover:underline" to={`/orders?customerId=${c.id}`}>See them all</Link></p>}</Card>}

      {tab === 'notes' && (
        <div className="grid gap-6 lg:grid-cols-[1fr_360px]">
          <Card title="Staff notes" pad={false}>
            {c.notes.length === 0 ? <div className="p-8"><Empty title="No notes yet" hint="Notes are private to staff and never shown to the customer." /></div> : (
              <ul className="divide-y divide-slate-100">{c.notes.map(n => (
                <li key={n.id} className="flex items-start justify-between gap-3 px-5 py-4">
                  <div className="min-w-0"><p className="whitespace-pre-wrap break-words text-sm text-slate-800">{n.text}</p><p className="mt-1 text-xs text-slate-400">{n.author}{n.mine && ' (you)'} · {dateTime(n.createdAtUtc)}</p></div>
                  {c.canManage && <button aria-label="Remove note" onClick={() => confirm('Remove this note?') && delNote.mutate(n.id)} className="rounded p-1.5 text-slate-300 hover:bg-rose-50 hover:text-rose-600"><Trash2 className="h-4 w-4" /></button>}
                </li>))}</ul>
            )}
          </Card>
          {c.canManage && (
            <Card title={<span className="flex items-center gap-2"><StickyNote className="h-4 w-4 text-slate-400" />Add a note</span>}>
              <Textarea rows={5} value={note} onChange={e => setNote(e.target.value)} placeholder="e.g. Prefers evening visits. Wants slim-fit collars." maxLength={1000} />
              <p className="mt-1 text-right text-xs text-slate-400">{note.length}/1000</p>
              <Button className="mt-2 w-full" variant="primary" disabled={note.trim().length < 2} loading={addNote.isPending} onClick={() => addNote.mutate()}>Add note</Button>
              <p className="mt-3 text-xs text-slate-400">Do not record passwords, card numbers or health details.</p>
            </Card>
          )}
        </div>
      )}

      {tab === 'activity' && (
        <Card>
          <ol className="relative space-y-5 border-l border-slate-200 pl-5">
            {c.events.map((e, i) => (
              <li key={i} className="relative">
                <span className={clsx('absolute -left-[26px] top-1 h-3 w-3 rounded-full ring-4 ring-white', e.kind === 'order' ? 'bg-brand-500' : 'bg-gold-500')} />
                <p className="text-sm font-medium text-slate-800">{e.text}</p>
                <p className="text-xs text-slate-400">{dateTime(e.atUtc)}{e.by && ` · ${e.by}`}</p>
                {e.reason && <p className="mt-0.5 text-sm text-slate-500">“{e.reason}”</p>}
              </li>
            ))}
          </ol>
          {has('audit.view') && <p className="mt-6 text-xs text-slate-400">Full history, including who opened this record: <Link className="text-brand-600 hover:underline" to={`/audit?entity=CustomerProfile&entityId=${c.id}`}>audit log</Link>.</p>}
        </Card>
      )}

      <Modal open={dlg === 'edit'} title="Edit customer details" onClose={() => setDlg(null)} footer={<><Button onClick={() => setDlg(null)}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!editOk} onClick={() => save.mutate()}>Save changes</Button></>}>
        <div className="space-y-4">
          <Field label="Full name"><Input value={f.fullName} onChange={e => setF({ ...f, fullName: e.target.value })} /></Field>
          <Field label="Phone"><Input value={f.phone} onChange={e => setF({ ...f, phone: e.target.value })} /></Field>
          <Field label="Email" hint="This is how the customer signs in."><Input type="email" value={f.email} onChange={e => setF({ ...f, email: e.target.value })} /></Field>
          <Field label="Reason (recorded in the audit log)"><Textarea rows={2} value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} placeholder="e.g. Customer called to correct their phone number" /></Field>
        </div>
      </Modal>

      <Modal open={dlg === 'active'} title={c.isActive ? 'Disable this account?' : 'Re-enable this account?'} onClose={() => setDlg(null)}
        footer={<><Button onClick={() => setDlg(null)}>Cancel</Button><Button variant={c.isActive ? 'danger' : 'primary'} loading={toggle.isPending} disabled={reason.trim().length < 3} onClick={() => toggle.mutate()}>{c.isActive ? 'Disable account' : 'Re-enable account'}</Button></>}>
        <div className="space-y-4">
          {c.isActive ? <>
            <p className="text-sm text-slate-600">{c.fullName} will be signed out everywhere straight away and will not be able to sign in or place orders. Their orders and records are kept.</p>
            {c.openOrders > 0 && <p className="rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-800 ring-1 ring-amber-200">They have {c.openOrders} open order{c.openOrders === 1 ? '' : 's'}. Those continue as normal, but the customer will not be able to follow them in the app.</p>}
          </> : <p className="text-sm text-slate-600">{c.fullName} will be able to sign in again.</p>}
          <Field label="Reason (recorded in the audit log)"><Textarea rows={2} value={reason} onChange={e => setReason(e.target.value)} /></Field>
        </div>
      </Modal>
    </>
  )
}

function OrderList({ orders }: { orders: Detail['recentOrders'] }) {
  return (
    <ul className="divide-y divide-slate-100">
      {orders.map(o => (
        <li key={o.id}>
          <Link to={`/orders/${o.id}`} className="flex items-center justify-between gap-3 py-3 hover:bg-slate-50">
            <span><span className="block text-sm font-medium text-slate-800">{o.orderNumber}</span><span className="block text-xs text-slate-400">{date(o.createdAtUtc)} · {o.items} item{o.items === 1 ? '' : 's'}</span></span>
            <span className="flex items-center gap-3">{o.total !== null && <span className="text-sm text-slate-600">{money(o.total)}</span>}<StatusBadge status={o.status} /></span>
          </Link>
        </li>
      ))}
    </ul>
  )
}

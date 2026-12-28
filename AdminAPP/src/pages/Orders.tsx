import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Download, Flame, Search, X } from 'lucide-react'
import clsx from 'clsx'
import { get } from '../lib/api'
import { download } from '../lib/download'
import { useAuth } from '../lib/auth'
import { useFeatures } from '../lib/features'
import { date, humanize, money } from '../lib/format'
import { Badge, Button, Card, DataTable, Input, Loading, PageHeader, Pager, Select, StatusBadge } from '../components/ui'

export interface BoardRow {
  id: string; orderNumber: string; customerId: string; customerName: string; status: string; stage: string; items: number; garments: string; fabricSource: string; fulfilmentType: string
  total: number | null; paid: number | null; balance: number | null; createdAtUtc: string; ageDays: number; promisedAtUtc: string | null; isRush: boolean; next: string | null; flags: string[]; lastChangeUtc: string
}
interface Board { items: BoardRow[]; total: number; page: number; pageSize: number; money: boolean }
interface Counts { stages: Record<string, number>; open: number; overdue: number; needsAction: number; rush: number; paymentDue: number }

export const FLAG_TONE: Record<string, 'red' | 'amber' | 'blue' | 'violet' | 'slate'> = { Rush: 'violet', Overdue: 'red', 'Due soon': 'amber', 'On hold': 'amber', Rework: 'amber', 'Deposit due': 'blue', 'Balance due': 'blue', 'Payment pending': 'slate' }

const STAGES = [
  { id: '', label: 'All' }, { id: 'open', label: 'Open' }, { id: 'quotation', label: 'Awaiting payment' }, { id: 'preparation', label: 'Fabric & prep' },
  { id: 'production', label: 'In production' }, { id: 'delivery', label: 'Ready & delivery' }, { id: 'hold', label: 'On hold' }, { id: 'done', label: 'Completed' }, { id: 'cancelled', label: 'Cancelled' },
]

const dueTone = (r: BoardRow) => r.flags.includes('Overdue') ? 'text-rose-600 font-semibold' : r.flags.includes('Due soon') ? 'text-amber-600 font-medium' : 'text-slate-600'

export default function Orders() {
  const nav = useNavigate()
  const { has } = useAuth()
  const companyFabric = !!useFeatures().data?.companyFabric
  const [sp, setSp] = useSearchParams()
  const g = (k: string) => sp.get(k) ?? ''
  const q = g('q'), stage = g('stage'), status = g('status'), flag = g('flag'), payment = g('payment'), fulfilment = g('fulfilment'), fabric = g('fabric'), from = g('from'), to = g('to'), sort = g('sort'), customerId = g('customerId')
  const page = Number(sp.get('page') ?? 1)
  const set = (patch: Record<string, string>) => { const n = new URLSearchParams(sp); for (const [k, v] of Object.entries({ page: '', ...patch })) v ? n.set(k, v) : n.delete(k); setSp(n, { replace: true }) }
  const params = { q: q || undefined, stage: stage || undefined, status: status || undefined, flag: flag || undefined, payment: payment || undefined, fulfilment: fulfilment || undefined, fabric: fabric || undefined, from: from || undefined, to: to || undefined, sort: sort || undefined, customerId: customerId || undefined }
  const filtered = !!(q || stage || status || flag || payment || fulfilment || fabric || from || to || customerId)

  const counts = useQuery({ queryKey: ['order-counts'], queryFn: () => get<Counts>('/admin/orders/counts'), refetchInterval: 60_000 })
  const { data, isLoading, isFetching } = useQuery({ queryKey: ['orders', params, page], queryFn: () => get<Board>('/admin/orders', { ...params, page, pageSize: 15 }), placeholderData: keepPreviousData, refetchInterval: 60_000 })
  const c = counts.data
  const stageCount = (id: string) => !c ? undefined : id === '' ? Object.values(c.stages).reduce((a, v) => a + v, 0) : id === 'open' ? Object.entries(c.stages).filter(([k]) => k !== 'done' && k !== 'cancelled').reduce((a, [, v]) => a + v, 0) : c.stages[id]
  const quick = [
    { id: 'attention', label: 'Needs action', n: c?.needsAction, tone: 'brand' }, { id: 'overdue', label: 'Overdue', n: c?.overdue, tone: 'rose' }, { id: 'rush', label: 'Rush', n: c?.rush, tone: 'violet' },
  ]

  return (
    <>
      <PageHeader title="Orders" subtitle="Every order from first request to delivery. See what each one needs next, who is waiting, and what is late."
        actions={has('orders.export') && <Button onClick={() => download('/admin/orders/export', params)}><Download className="h-4 w-4" />Export CSV</Button>} />

      <div className="mb-3 flex flex-wrap gap-2">
        {STAGES.map(s => {
          const on = !status && !flag && stage === s.id
          return (
            <button key={s.id} onClick={() => set({ stage: s.id, status: '', flag: '' })} className={clsx('rounded-full border px-3.5 py-1.5 text-sm font-medium transition', on ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 bg-white text-slate-600 hover:bg-slate-50')}>
              {s.label}{stageCount(s.id) !== undefined && <span className="ml-1.5 text-xs text-slate-400">{stageCount(s.id)}</span>}
            </button>
          )
        })}
      </div>
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <span className="text-xs font-semibold uppercase tracking-wide text-slate-400">Quick views</span>
        {quick.map(f => (
          <button key={f.id} onClick={() => set({ flag: flag === f.id ? '' : f.id, stage: '', status: '' })} className={clsx('inline-flex items-center gap-1.5 rounded-full border px-3 py-1 text-sm font-medium transition', flag === f.id ? 'border-brand-600 bg-brand-600 text-white' : 'border-slate-200 bg-white text-slate-600 hover:bg-slate-50')}>
            {f.id === 'rush' && <Flame className="h-3.5 w-3.5" />}{f.label}{f.n !== undefined && <span className={clsx('rounded-full px-1.5 text-xs', flag === f.id ? 'bg-white/20' : f.n > 0 && f.id === 'overdue' ? 'bg-rose-100 text-rose-700' : 'bg-slate-100 text-slate-500')}>{f.n}</span>}
          </button>
        ))}
        {has('orders.payment', 'orders.quote', 'reports.finance') && <button onClick={() => set({ payment: payment === 'due' ? '' : 'due' })} className={clsx('rounded-full border px-3 py-1 text-sm font-medium transition', payment === 'due' ? 'border-brand-600 bg-brand-600 text-white' : 'border-slate-200 bg-white text-slate-600 hover:bg-slate-50')}>Payment due{c && <span className="ml-1.5 text-xs opacity-70">{c.paymentDue}</span>}</button>}
        {status && <button onClick={() => set({ status: '' })} className="inline-flex items-center gap-1 rounded-full bg-slate-800 px-3 py-1 text-sm text-white">Status: {humanize(status)}<X className="h-3.5 w-3.5" /></button>}
        {customerId && <button onClick={() => set({ customerId: '' })} className="inline-flex items-center gap-1 rounded-full bg-slate-800 px-3 py-1 text-sm text-white">One customer<X className="h-3.5 w-3.5" /></button>}
      </div>

      <Card pad={false}>
        <div className="flex flex-wrap items-center gap-3 border-b border-slate-100 p-4">
          <div className="relative min-w-60 flex-1 max-w-md"><Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-400" /><Input className="!pl-9" placeholder="Order #, customer name, email or phone…" value={q} onChange={e => set({ q: e.target.value })} /></div>
          <div className="flex items-center gap-1.5"><Input type="date" className="!w-38" value={from} max={to || undefined} onChange={e => set({ from: e.target.value })} aria-label="Created from" /><span className="text-slate-400">–</span><Input type="date" className="!w-38" value={to} min={from || undefined} onChange={e => set({ to: e.target.value })} aria-label="Created to" /></div>
          <Select className="!w-40" value={fulfilment} onChange={e => set({ fulfilment: e.target.value })} aria-label="Service"><option value="">Any service</option><option value="ShopService">Shop service</option><option value="HomeService">Home visit</option></Select>
          {companyFabric && <Select className="!w-40" value={fabric} onChange={e => set({ fabric: e.target.value })} aria-label="Fabric"><option value="">Any fabric</option><option value="CompanyProvided">Our fabric</option><option value="CustomerProvided">Customer's fabric</option></Select>}
          {data?.money && <Select className="!w-40" value={payment === 'due' ? '' : payment} onChange={e => set({ payment: e.target.value })} aria-label="Payment"><option value="">Any payment state</option><option value="unpaid">Nothing paid</option><option value="partial">Part paid</option><option value="paid">Paid in full</option></Select>}
          <Select className="!w-44" value={sort} onChange={e => set({ sort: e.target.value })} aria-label="Sort by"><option value="">Rush first, newest</option><option value="oldest">Oldest first</option><option value="due">Promised date</option><option value="customer">Customer A–Z</option>{data?.money && <option value="value">Highest value</option>}{data?.money && <option value="balance">Highest balance</option>}</Select>
          {filtered && <button onClick={() => setSp({}, { replace: true })} className="text-sm text-brand-600 hover:underline">Clear all</button>}
          {isFetching && !isLoading && <span className="text-xs text-slate-400">Updating…</span>}
        </div>
        {isLoading || !data ? <Loading /> : (<>
          <DataTable rows={data.items} rowKey={r => r.id} onRowClick={r => nav(`/orders/${r.id}`)} empty={<p className="py-10 text-center text-sm text-slate-500">No orders match these filters.</p>} columns={[
            { header: 'Order', cell: r => (
              <div>
                <p className="flex items-center gap-1.5 font-semibold text-brand-700">{r.isRush && <Flame className="h-4 w-4 text-violet-500" aria-label="Rush" />}{r.orderNumber}</p>
                <p className="text-xs text-slate-400">{date(r.createdAtUtc)} · {r.ageDays === 0 ? 'today' : `${r.ageDays} d ago`}</p>
              </div>) },
            { header: 'Customer', cell: r => <Link to={`/customers/${r.customerId}`} onClick={e => e.stopPropagation()} className="font-medium text-slate-800 hover:text-brand-700 hover:underline">{r.customerName}</Link> },
            { header: 'Garments', cell: r => <span className="text-slate-600">{r.garments}</span> },
            { header: 'Status & next step', cell: r => (
              <div className="space-y-1">
                <div className="flex flex-wrap items-center gap-1"><StatusBadge status={r.status} />{r.flags.filter(f => f !== 'Rush').map(f => <Badge key={f} tone={FLAG_TONE[f]}>{f}</Badge>)}</div>
                {r.next && <p className="text-xs text-slate-500">{r.next}</p>}
              </div>) },
            { header: 'Promised', cell: r => r.promisedAtUtc ? <span className={dueTone(r)}>{date(r.promisedAtUtc)}</span> : <span className="text-slate-300">—</span> },
            ...(data.money ? [{ header: 'Total', cell: (r: BoardRow) => r.total ? <div><p className="font-medium">{money(r.total)}</p>{(r.balance ?? 0) > 0 && <p className="text-xs text-rose-600">{money(r.balance)} due</p>}</div> : <span className="text-slate-300">No price yet</span> }] : []),
          ]} />
          <Pager page={page} pageSize={15} total={data.total} onChange={p => set({ page: String(p) })} />
        </>)}
      </Card>
    </>
  )
}

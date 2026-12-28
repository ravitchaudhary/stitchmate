import { useSearchParams, useNavigate } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Download, Search } from 'lucide-react'
import clsx from 'clsx'
import { get } from '../lib/api'
import { download } from '../lib/download'
import { useAuth } from '../lib/auth'
import { date, money } from '../lib/format'
import { Badge, Button, Card, DataTable, Input, Loading, PageHeader, Pager, Select } from '../components/ui'

export interface CustomerRow { id: string; userId: string; fullName: string; email: string; phone: string; orders: number; openOrders: number; lifetimeValue: number | null; lastOrderAtUtc: string | null; joinedAtUtc: string; lastLoginUtc: string | null; isActive: boolean; area: string | null; tags: string[] }
interface List { items: CustomerRow[]; total: number; page: number; pageSize: number }
interface Counts { all: number; active: number; disabled: number; new30: number; repeat: number; withOpenOrders: number; noOrders: number; lapsed: number }
interface Area { id: string; name: string }

export const TAG_TONE: Record<string, 'green' | 'blue' | 'amber' | 'red' | 'slate' | 'violet'> = { New: 'green', Repeat: 'violet', 'Open order': 'blue', Lapsed: 'amber', Disabled: 'red' }
export const initials = (n: string) => n.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0]?.toUpperCase()).join('')

const SEGMENTS: { id: string; label: string; count: (c: Counts) => number }[] = [
  { id: '', label: 'All', count: c => c.all },
  { id: 'new', label: 'New (30 days)', count: c => c.new30 },
  { id: 'repeat', label: 'Repeat', count: c => c.repeat },
  { id: 'open', label: 'With open orders', count: c => c.withOpenOrders },
  { id: 'noorders', label: 'No orders yet', count: c => c.noOrders },
  { id: 'lapsed', label: 'Lapsed (90+ days)', count: c => c.lapsed },
  { id: 'disabled', label: 'Disabled', count: c => c.disabled },
]

export default function Customers() {
  const nav = useNavigate()
  const { has } = useAuth()
  const [sp, setSp] = useSearchParams()
  const q = sp.get('q') ?? '', segment = sp.get('segment') ?? '', areaId = sp.get('area') ?? '', sort = sp.get('sort') ?? '', page = Number(sp.get('page') ?? 1)
  const set = (patch: Record<string, string>) => { const n = new URLSearchParams(sp); for (const [k, v] of Object.entries({ page: '1', ...patch })) v ? n.set(k, v) : n.delete(k); setSp(n, { replace: true }) }
  const params = { q: q || undefined, segment: segment || undefined, areaId: areaId || undefined, sort: sort || undefined }

  const counts = useQuery({ queryKey: ['customer-counts'], queryFn: () => get<Counts>('/admin/customers/counts') })
  const areas = useQuery({ enabled: has('visits.view'), queryKey: ['areas-lite'], queryFn: () => get<Area[]>('/admin/service-areas') })
  const { data, isLoading, isFetching } = useQuery({ queryKey: ['customers', q, segment, areaId, sort, page], queryFn: () => get<List>('/admin/customers', { ...params, page, pageSize: 15 }), placeholderData: keepPreviousData })
  const showValue = data?.items.some(r => r.lifetimeValue !== null)

  return (
    <>
      <PageHeader title="Customers" subtitle="Find a customer, see their orders and history, correct their details and keep private notes. Opening a customer is recorded."
        actions={has('customers.export') && <Button onClick={() => download('/admin/customers/export', params)}><Download className="h-4 w-4" />Export CSV</Button>} />

      <div className="mb-4 flex flex-wrap gap-2">
        {SEGMENTS.map(s => (
          <button key={s.id} onClick={() => set({ segment: s.id })} className={clsx('rounded-full border px-3.5 py-1.5 text-sm font-medium transition', segment === s.id ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 bg-white text-slate-600 hover:bg-slate-50')}>
            {s.label}{counts.data && <span className="ml-1.5 text-xs text-slate-400">{s.count(counts.data)}</span>}
          </button>
        ))}
      </div>

      <Card pad={false}>
        <div className="flex flex-wrap items-center gap-3 border-b border-slate-100 p-4">
          <div className="relative min-w-64 flex-1 max-w-md"><Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-400" /><Input className="!pl-9" placeholder="Name, email, phone or order number…" value={q} onChange={e => set({ q: e.target.value })} /></div>
          {areas.data && <Select className="!w-48" value={areaId} onChange={e => set({ area: e.target.value })} aria-label="Service area"><option value="">All areas</option>{areas.data.map(a => <option key={a.id} value={a.id}>{a.name}</option>)}</Select>}
          <Select className="!w-48" value={sort} onChange={e => set({ sort: e.target.value })} aria-label="Sort by">
            <option value="">Newest first</option><option value="name">Name A–Z</option><option value="orders">Most orders</option><option value="last">Latest order</option>{showValue && <option value="value">Highest value</option>}
          </Select>
          {isFetching && !isLoading && <span className="text-xs text-slate-400">Updating…</span>}
        </div>
        {isLoading || !data ? <Loading /> : (<>
          <DataTable rows={data.items} rowKey={c => c.id} onRowClick={c => nav(`/customers/${c.id}`)} empty={<p className="py-10 text-center text-sm text-slate-500">No customers match these filters.</p>} columns={[
            { header: 'Customer', cell: c => (
              <div className="flex items-center gap-3">
                <div className={clsx('grid h-9 w-9 shrink-0 place-items-center rounded-full text-xs font-semibold', c.isActive ? 'bg-brand-100 text-brand-700' : 'bg-slate-100 text-slate-400')}>{initials(c.fullName)}</div>
                <div className="min-w-0"><p className="truncate font-medium text-slate-800">{c.fullName}</p><p className="truncate text-xs text-slate-400">{c.email} · {c.phone}</p></div>
              </div>) },
            { header: 'Tags', cell: c => <div className="flex flex-wrap gap-1">{c.tags.map(t => <Badge key={t} tone={TAG_TONE[t]}>{t}</Badge>)}</div> },
            { header: 'Orders', cell: c => <span>{c.orders}{c.openOrders > 0 && <span className="ml-1 text-xs text-brand-600">({c.openOrders} open)</span>}</span> },
            ...(showValue ? [{ header: 'Lifetime value', cell: (c: CustomerRow) => c.lifetimeValue ? money(c.lifetimeValue) : <span className="text-slate-300">—</span> }] : []),
            { header: 'Last order', cell: c => c.lastOrderAtUtc ? date(c.lastOrderAtUtc) : <span className="text-slate-300">—</span>, className: 'text-slate-500' },
            { header: 'Area', cell: c => c.area ?? <span className="text-slate-300">—</span>, className: 'text-slate-500' },
            { header: 'Joined', cell: c => date(c.joinedAtUtc), className: 'text-slate-500' },
          ]} />
          <Pager page={page} pageSize={15} total={data.total} onChange={p => set({ page: String(p) })} />
        </>)}
      </Card>
    </>
  )
}

import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Area, Bar, CartesianGrid, ComposedChart, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { AlertTriangle, ArrowRight, CheckCircle2, Clock, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import { get } from '../lib/api'
import { useAuth } from '../lib/auth'
import { fmt } from '../lib/reports'
import { humanize, money } from '../lib/format'
import { Badge, Card, Empty, Loading, PageHeader } from '../components/ui'
import { Delta } from '../components/Delta'

interface Attention { key: string; label: string; hint: string; count: number; severity: 'critical' | 'warn' | 'info'; link: string }
interface Kpi { key: string; label: string; value: number; format: 'money' | 'number'; previous: number | null; previousLabel: string | null; hint: string | null }
interface Dash {
  generatedAtUtc: string; todayIst: string; finance: boolean
  attention: Attention[]; kpis: Kpi[]
  trend: { day: string; orders: number; collected: number | null }[]
  pipeline: { key: string; label: string; count: number }[]
  schedule: { id: string; orderId: string; orderNumber: string; customer: string; tailor: string; startUtc: string; endUtc: string; status: string; late: boolean }[] | null
  lowStock: { id: string; name: string; available: number; reorderLevel: number }[] | null
  topGarments: { name: string; count: number; revenue: number | null }[] | null
  corrections: { name: string; count: number }[] | null
}

const SEV = {
  critical: { bar: 'border-l-rose-500', chip: 'bg-rose-50 text-rose-700', label: 'Urgent' },
  warn: { bar: 'border-l-amber-500', chip: 'bg-amber-50 text-amber-700', label: 'Soon' },
  info: { bar: 'border-l-sky-400', chip: 'bg-sky-50 text-sky-700', label: 'FYI' },
}
const time = (s: string) => new Date(s).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Kolkata' })
const dayTick = (s: unknown) => typeof s !== "string" ? String(s ?? '') : new Date(`${s}T00:00:00Z`).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', timeZone: 'UTC' })
const STAGE_TONE: Record<string, string> = { verification: 'bg-sky-500', quotation: 'bg-indigo-500', preparation: 'bg-violet-500', production: 'bg-gold-500', delivery: 'bg-emerald-500', hold: 'bg-slate-400' }

export default function Dashboard() {
  const { has, user } = useAuth()
  const storage = useQuery({ enabled: has('settings.manage'), queryKey: ['storage-health'], retry: false, queryFn: () => get<{ provider: string; location: string; publicAccessDisabled: boolean; roundTripMs: number }>('/admin/storage/health') })
  const { data, isLoading, isFetching, refetch, dataUpdatedAt } = useQuery({ queryKey: ['dashboard'], queryFn: () => get<Dash>('/admin/dashboard'), refetchInterval: 60_000 })
  if (isLoading || !data) return <Loading />
  const hour = Number(new Date().toLocaleString('en-IN', { hour: 'numeric', hour12: false, timeZone: 'Asia/Kolkata' }))
  const first = user?.fullName.split(' ')[0]
  const totalPipeline = data.pipeline.reduce((s, p) => s + p.count, 0)
  const trendCol = data.trend.some(t => t.collected !== null)

  return (
    <>
      <PageHeader title={`Good ${hour < 12 ? 'morning' : hour < 18 ? 'afternoon' : 'evening'}${first ? `, ${first}` : ''}`}
        subtitle={`${new Date(`${data.todayIst}T00:00:00Z`).toLocaleDateString('en-IN', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' })} · India time`}
        actions={<div className="flex items-center gap-3">
          {has('settings.manage') && (storage.isLoading ? null : storage.data
            ? <span title={storage.data.location} className="hidden items-center gap-2 text-xs text-slate-500 md:flex"><span className="h-2 w-2 rounded-full bg-emerald-500" />Photo storage: {storage.data.provider}, {storage.data.roundTripMs} ms</span>
            : <span className="hidden items-center gap-2 text-xs text-rose-600 md:flex"><span className="h-2 w-2 rounded-full bg-rose-500" />Photo storage needs attention</span>)}
          <button onClick={() => refetch()} className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 bg-white px-3 py-1.5 text-xs text-slate-500 hover:bg-slate-50" title="Refreshes by itself every minute">
            <RefreshCw className={clsx('h-3.5 w-3.5', isFetching && 'animate-spin')} />Updated {new Date(dataUpdatedAt).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' })}
          </button>
        </div>} />

      {/* ---------------------------------------------------------------- needs attention */}
      <section aria-label="Needs attention" className="mb-6">
        <h2 className="mb-2 text-sm font-semibold uppercase tracking-[0.12em] text-slate-500">Needs attention</h2>
        {data.attention.length === 0 ? (
          <div className="flex items-center gap-3 rounded-xl bg-emerald-50 px-5 py-4 text-emerald-800 ring-1 ring-emerald-200"><CheckCircle2 className="h-6 w-6" /><div><p className="font-semibold">All clear</p><p className="text-sm text-emerald-700">Nothing is waiting on you right now.</p></div></div>
        ) : (
          <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            {data.attention.map(a => (
              <Link key={a.key} to={a.link} className={clsx('card fade-in group flex items-start gap-4 border-l-4 p-4 transition hover:shadow-md', SEV[a.severity].bar)}>
                <span className="text-3xl font-semibold leading-none text-slate-900">{a.count}</span>
                <span className="min-w-0 flex-1">
                  <span className="flex items-center gap-2"><span className="text-sm font-semibold text-slate-800">{a.label}</span><span className={clsx('rounded px-1.5 py-0.5 text-[10px] font-semibold uppercase tracking-wide', SEV[a.severity].chip)}>{SEV[a.severity].label}</span></span>
                  <span className="mt-0.5 block text-xs text-slate-500">{a.hint}</span>
                </span>
                <ArrowRight className="mt-1 h-4 w-4 shrink-0 text-slate-300 transition group-hover:translate-x-0.5 group-hover:text-brand-600" />
              </Link>
            ))}
          </div>
        )}
      </section>

      {/* ---------------------------------------------------------------- numbers */}
      <section aria-label="Key numbers" className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {data.kpis.map(k => (
          <div key={k.key} className="card fade-in p-4">
            <p className="text-xs font-medium uppercase tracking-wide text-slate-500">{k.label}</p>
            <p className="mt-1 text-2xl font-semibold text-slate-900">{k.format === 'money' ? money(k.value) : k.value.toLocaleString('en-IN')}</p>
            <div className="mt-1 min-h-5">{k.previous !== null ? <Delta current={k.value} previous={k.previous} label={k.previousLabel} /> : <span className="text-xs text-slate-400">{k.hint}</span>}</div>
          </div>
        ))}
      </section>

      <div className="mt-6 grid gap-6 xl:grid-cols-3">
        <Card title="Last 30 days" className="xl:col-span-2" actions={has('analytics.view') && <Link to="/analytics" className="text-xs font-medium text-brand-600 hover:underline">Open analytics →</Link>}>
          <div className="h-72">
            <ResponsiveContainer>
              <ComposedChart data={data.trend} margin={{ left: -8, right: trendCol ? -4 : 8, top: 8 }}>
                <defs><linearGradient id="gc" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#c8963e" stopOpacity={0.35} /><stop offset="100%" stopColor="#c8963e" stopOpacity={0} /></linearGradient></defs>
                <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" vertical={false} />
                <XAxis dataKey="day" tickFormatter={dayTick} tick={{ fontSize: 11, fill: '#64748b' }} tickLine={false} axisLine={false} interval={4} />
                <YAxis yAxisId="o" allowDecimals={false} tick={{ fontSize: 11, fill: '#64748b' }} tickLine={false} axisLine={false} width={36} />
                {trendCol && <YAxis yAxisId="m" orientation="right" tickFormatter={v => fmt(v, 'money').replace(/\.\d+/, '')} tick={{ fontSize: 11, fill: '#64748b' }} tickLine={false} axisLine={false} width={64} />}
                <Tooltip labelFormatter={dayTick} formatter={(v, n) => [n === 'Collected' ? money(Number(v)) : v, n]} contentStyle={{ borderRadius: 10, border: '1px solid #e2e8f0', fontSize: 12 }} />
                <Legend wrapperStyle={{ fontSize: 12 }} />
                <Bar yAxisId="o" dataKey="orders" name="New orders" fill="#2c4d8a" radius={[4, 4, 0, 0]} />
                {trendCol && <Area yAxisId="m" type="monotone" dataKey="collected" name="Collected" stroke="#c8963e" strokeWidth={2.5} fill="url(#gc)" />}
              </ComposedChart>
            </ResponsiveContainer>
          </div>
        </Card>

        <Card title="Where orders are now" actions={<span className="text-xs text-slate-400">{totalPipeline} orders</span>}>
          {totalPipeline === 0 ? <Empty title="No open orders" /> : (
            <>
              <div className="mb-4 flex h-3 overflow-hidden rounded-full bg-slate-100">{data.pipeline.filter(p => p.count > 0).map(p => <span key={p.key} className={STAGE_TONE[p.key]} style={{ width: `${(p.count / totalPipeline) * 100}%` }} title={`${p.label}: ${p.count}`} />)}</div>
              <ul className="space-y-2.5">
                {data.pipeline.map(p => (
                  <li key={p.key} className="flex items-center justify-between text-sm"><span className="flex items-center gap-2 text-slate-600"><span className={clsx('h-2.5 w-2.5 rounded-full', STAGE_TONE[p.key])} />{p.label}</span><span className="font-semibold text-slate-800">{p.count}</span></li>
                ))}
              </ul>
            </>
          )}
        </Card>

        {data.schedule && (
          <Card title="Today's field visits" className="xl:col-span-2" actions={has('visits.view') && <Link to="/visits" className="text-xs font-medium text-brand-600 hover:underline">Visit board →</Link>} pad={false}>
            {data.schedule.length === 0 ? <div className="px-5 py-8"><Empty title="No visits scheduled today" /></div> : (
              <ul className="divide-y divide-slate-100">
                {data.schedule.map(v => (
                  <li key={v.id}>
                    <Link to={`/orders/${v.orderId}`} className="flex items-center gap-4 px-5 py-3 hover:bg-slate-50">
                      <span className="flex w-24 shrink-0 items-center gap-1.5 text-sm font-medium text-slate-700"><Clock className="h-3.5 w-3.5 text-slate-400" />{time(v.startUtc)}</span>
                      <span className="min-w-0 flex-1"><span className="block truncate text-sm font-medium text-slate-800">{v.customer}</span><span className="block truncate text-xs text-slate-400">{v.orderNumber} · {v.tailor}</span></span>
                      {v.late && <Badge tone="red">Late</Badge>}
                      <Badge tone={v.status === 'Completed' ? 'green' : v.status === 'Failed' ? 'red' : v.status === 'Assigned' ? 'slate' : 'blue'}>{humanize(v.status)}</Badge>
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}

        {data.lowStock && (
          <Card title={<span className="flex items-center gap-2"><AlertTriangle className="h-4 w-4 text-amber-500" />Low fabric stock</span>}>
            {data.lowStock.length === 0 ? <p className="text-sm text-slate-500">All fabrics are above their reorder level.</p> : (
              <ul className="divide-y divide-slate-100">
                {data.lowStock.map(f => (
                  <li key={f.id} className="flex items-center justify-between py-2.5 text-sm"><span className="font-medium text-slate-700">{f.name}</span><span className="rounded-full bg-rose-50 px-2.5 py-0.5 text-xs font-semibold text-rose-700">{f.available} m left</span></li>
                ))}
              </ul>
            )}
          </Card>
        )}

        {data.topGarments && (
          <Card title="Most ordered, last 30 days">
            {data.topGarments.length === 0 ? <p className="text-sm text-slate-500">No orders in this period.</p> : (
              <ul className="space-y-3">
                {data.topGarments.map(g => {
                  const max = data.topGarments![0].count
                  return (
                    <li key={g.name}>
                      <div className="flex justify-between text-sm"><span className="font-medium text-slate-700">{g.name}</span><span className="text-slate-500">{g.count} × {g.revenue !== null && <span className="text-slate-400">{money(g.revenue)}</span>}</span></div>
                      <div className="mt-1 h-1.5 rounded-full bg-slate-100"><div className="h-1.5 rounded-full bg-brand-500" style={{ width: `${(g.count / max) * 100}%` }} /></div>
                    </li>
                  )
                })}
              </ul>
            )}
          </Card>
        )}

        {data.corrections && data.corrections.length > 0 && (
          <Card title="Most-corrected measurements" className="xl:col-span-2">
            <div className="flex flex-wrap gap-3">
              {data.corrections.map(c => (
                <div key={c.name} className="min-w-40 rounded-xl border border-slate-200 px-4 py-3">
                  <p className="text-xs uppercase tracking-wide text-slate-400">{humanize(c.name.replace(/_/g, ' '))}</p>
                  <p className="text-xl font-semibold text-slate-800">{c.count} <span className="text-xs font-normal text-slate-400">corrections</span></p>
                </div>
              ))}
            </div>
          </Card>
        )}
      </div>
    </>
  )
}

import { useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Cell, Pie, PieChart, ResponsiveContainer, Tooltip } from 'recharts'
import { Info, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import { errorMessage, get } from '../lib/api'
import { dateTime } from '../lib/format'
import { addDays, fmt, istDay, presets, type ReportChartT, type ReportTableT } from '../lib/reports'
import { Card, Empty, Input, Loading, PageHeader, Select } from '../components/ui'
import { ChartView, TableView } from '../components/ReportParts'
import { Delta } from '../components/Delta'

interface Kpi { key: string; label: string; value: number; format: string; previous: number | null; deltaPct: number | null; hint: string | null; lowerIsBetter: boolean }
interface Result {
  generatedAtUtc: string; from: string; to: string; previousFrom: string; previousTo: string; granularity: 'day' | 'week' | 'month'; finance: boolean
  kpis: Kpi[]; charts: ReportChartT[]
  funnel: { key: string; label: string; count: number; pctOfStart: number; pctOfPrevious: number | null }[]
  cycle: { label: string; medianDays: number | null; p90Days: number | null; samples: number }[]
  mix: { group: string; label: string; count: number }[]
  tables: ReportTableT[]; notes: string[]
}

const COLORS = ['#2c4d8a', '#c8963e', '#059669', '#e11d48', '#7c3aed', '#0891b2']
const short = (d: string) => new Date(`${d}T00:00:00Z`).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })

function Donut({ title, slices }: { title: string; slices: { label: string; count: number }[] }) {
  const total = slices.reduce((s, x) => s + x.count, 0)
  return (
    <div>
      <p className="mb-1 text-center text-xs font-semibold uppercase tracking-wide text-slate-500">{title}</p>
      <div className="h-36">
        <ResponsiveContainer>
          <PieChart>
            <Pie data={slices} dataKey="count" nameKey="label" innerRadius={38} outerRadius={58} paddingAngle={2} stroke="none">{slices.map((_, i) => <Cell key={i} fill={COLORS[i % COLORS.length]} />)}</Pie>
            <Tooltip formatter={(v, n) => [`${v} (${Math.round((Number(v) / total) * 100)}%)`, n]} contentStyle={{ borderRadius: 10, border: '1px solid #e2e8f0', fontSize: 12 }} />
          </PieChart>
        </ResponsiveContainer>
      </div>
      <ul className="mt-1 space-y-0.5 text-xs">{slices.map((s, i) => <li key={s.label} className="flex items-center justify-between"><span className="flex items-center gap-1.5 text-slate-600"><span className="h-2 w-2 rounded-full" style={{ background: COLORS[i % COLORS.length] }} />{s.label}</span><span className="font-medium text-slate-800">{s.count} · {Math.round((s.count / total) * 100)}%</span></li>)}</ul>
    </div>
  )
}

export default function Analytics() {
  const [sp, setSp] = useSearchParams()
  const today = istDay()
  const from = sp.get('from') ?? addDays(today, -29)
  const to = sp.get('to') ?? today
  const gran = sp.get('by') ?? 'auto'
  const setRange = (f: string, t: string) => { const n = new URLSearchParams(sp); n.set('from', f); n.set('to', t); setSp(n, { replace: true }) }
  const { data, isLoading, isFetching, error, refetch } = useQuery({
    queryKey: ['analytics', from, to, gran],
    queryFn: () => get<Result>('/admin/analytics', { from, to, granularity: gran }),
    placeholderData: keepPreviousData, retry: false,
  })

  return (
    <>
      <PageHeader title="Analytics" subtitle="How the business is trending, where orders are lost, and what customers buy. Every figure is compared with the period just before."
        actions={<button onClick={() => refetch()} className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 bg-white px-3 py-1.5 text-xs text-slate-500 hover:bg-slate-50"><RefreshCw className={clsx('h-3.5 w-3.5', isFetching && 'animate-spin')} />Refresh</button>} />

      <Card className="mb-6">
        <div className="flex flex-wrap items-center gap-2">
          {presets().map(p => <button key={p.label} onClick={() => setRange(p.from, p.to)} className={clsx('rounded-full border px-3 py-1 text-xs font-medium transition', p.from === from && p.to === to ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 text-slate-600 hover:bg-slate-50')}>{p.label}</button>)}
          <span className="mx-1 h-5 w-px bg-slate-200" />
          <Input type="date" className="!w-40" value={from} max={to} onChange={e => e.target.value && setRange(e.target.value, to)} aria-label="From" />
          <span className="text-slate-400">to</span>
          <Input type="date" className="!w-40" value={to} min={from} max={today} onChange={e => e.target.value && setRange(from, e.target.value)} aria-label="To" />
          <Select className="!w-36" value={gran} onChange={e => { const n = new URLSearchParams(sp); n.set('by', e.target.value); setSp(n, { replace: true }) }} aria-label="Group by">
            <option value="auto">Group: auto</option><option value="day">By day</option><option value="week">By week</option><option value="month">By month</option>
          </Select>
        </div>
        {data && <p className="mt-3 text-xs text-slate-400">{short(data.from)} – {short(data.to)} compared with {short(data.previousFrom)} – {short(data.previousTo)} · generated {dateTime(data.generatedAtUtc)}</p>}
      </Card>

      {error ? <Card><p className="text-sm text-rose-600">{errorMessage(error)}</p></Card> : isLoading || !data ? <Loading /> : (
        <div className={clsx('space-y-6 transition', isFetching && 'opacity-60')}>
          <section className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {data.kpis.map(k => (
              <div key={k.key} className="card fade-in p-4">
                <p className="text-xs font-medium uppercase tracking-wide text-slate-500">{k.label}</p>
                <p className="mt-1 text-2xl font-semibold text-slate-900">{fmt(k.value, k.format)}</p>
                <div className="mt-1"><Delta pct={k.deltaPct} previous={k.previous} current={k.value} lowerIsBetter={k.lowerIsBetter} label="previous period" /></div>
                {k.hint && <p className="mt-1 text-xs text-slate-400">{k.hint}</p>}
              </div>
            ))}
          </section>

          <div className="grid gap-6 xl:grid-cols-2">{data.charts.map(c => <ChartView key={c.key} chart={c} />)}</div>

          <div className="grid gap-6 xl:grid-cols-3">
            <Card title="Order funnel" className="xl:col-span-2">
              {data.funnel[0].count === 0 ? <Empty title="No orders were received in this period" /> : (
                <ol className="space-y-3">
                  {data.funnel.map((s, i) => (
                    <li key={s.key}>
                      <div className="mb-1 flex items-baseline justify-between text-sm">
                        <span className="font-medium text-slate-700">{s.label}</span>
                        <span className="text-slate-500"><b className="text-slate-900">{s.count}</b> · {s.pctOfStart}% of received{i > 0 && s.pctOfPrevious !== null && <span className={clsx('ml-2 text-xs', s.pctOfPrevious < 50 ? 'text-rose-600' : 'text-slate-400')}>{s.pctOfPrevious}% of previous step</span>}</span>
                      </div>
                      <div className="h-3 rounded-full bg-slate-100"><div className="h-3 rounded-full bg-gradient-to-r from-brand-600 to-brand-400" style={{ width: `${Math.max(s.pctOfStart, s.count > 0 ? 1.5 : 0)}%` }} /></div>
                    </li>
                  ))}
                </ol>
              )}
              <p className="mt-4 flex items-start gap-1.5 text-xs text-slate-400"><Info className="mt-0.5 h-3.5 w-3.5 shrink-0" />Recent orders have not had time to progress, so later steps look low for short or very recent ranges.</p>
            </Card>

            <Card title="How long things take">
              <ul className="divide-y divide-slate-100">
                {data.cycle.map(c => (
                  <li key={c.label} className="py-2.5">
                    <p className="text-sm text-slate-600">{c.label}</p>
                    {c.medianDays === null ? <p className="text-xs text-slate-400">Not enough orders yet</p> : (
                      <p className="text-sm"><b className="text-lg font-semibold text-slate-900">{c.medianDays}</b> <span className="text-slate-500">days typical</span><span className="ml-2 text-xs text-slate-400">9 in 10 within {c.p90Days} d · {c.samples} orders</span></p>
                    )}
                  </li>
                ))}
              </ul>
            </Card>
          </div>

          {data.mix.length > 0 && (
            <Card title="Order mix">
              <div className="grid gap-8 sm:grid-cols-3">
                {['Fabric', 'Service', 'Customers'].map(g => { const s = data.mix.filter(m => m.group === g); return s.length ? <Donut key={g} title={g === 'Fabric' ? 'Whose fabric' : g === 'Service' ? 'How served' : 'Customers ordering'} slices={s} /> : null })}
              </div>
            </Card>
          )}

          <div className="grid gap-6 xl:grid-cols-2">{data.tables.map(t => <TableView key={t.key} table={t} fileBase={`analytics-${data.from}_${data.to}`} />)}</div>

          <Card title="How these numbers are calculated"><ul className="list-disc space-y-1.5 pl-5 text-sm text-slate-500">{data.notes.map(n => <li key={n}>{n}</li>)}</ul></Card>
        </div>
      )}
    </>
  )
}

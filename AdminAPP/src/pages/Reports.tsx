import { Fragment } from 'react'
import { Navigate, NavLink, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Info, Printer, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import { errorMessage, get } from '../lib/api'
import { dateTime } from '../lib/format'
import { addDays, istDay, presets, type ReportInfo, type ReportResultT } from '../lib/reports'
import { Button, Card, Input, Loading, PageHeader, Select } from '../components/ui'
import { ChartView, KpiCard, TableView } from '../components/ReportParts'

export default function Reports() {
  const { key } = useParams()
  const nav = useNavigate()
  const [sp, setSp] = useSearchParams()
  const today = istDay()
  const from = sp.get('from') ?? addDays(today, -29)
  const to = sp.get('to') ?? today
  const list = useQuery({ queryKey: ['report-list'], queryFn: () => get<ReportInfo[]>('/admin/reports') })
  const info = list.data?.find(r => r.key === key)

  const report = useQuery({
    enabled: !!info,
    queryKey: ['report', key, info?.usesRange ? from : '', info?.usesRange ? to : ''],
    queryFn: () => get<ReportResultT>(`/admin/reports/${key}`, info!.usesRange ? { from, to } : undefined),
    placeholderData: keepPreviousData,
    retry: false,
  })

  if (list.isLoading) return <Loading />
  if (!list.data?.length) return <Card><p className="text-sm text-slate-500">You do not have access to any reports.</p></Card>
  if (!key || !info) return <Navigate to={`/reports/${list.data[0].key}`} replace />

  const groups = list.data.reduce<Record<string, ReportInfo[]>>((a, r) => ((a[r.group] ??= []).push(r), a), {})
  const setRange = (f: string, t: string) => setSp({ from: f, to: t }, { replace: true })
  const data = report.data
  const rangeLabel = info.usesRange ? `${from} → ${to}` : 'as of now'

  return (
    <>
      <PageHeader title="Reports" subtitle="Operational and financial insight. Dates follow India time; every table can be exported to CSV."
        actions={<><Button className="no-print print:hidden" onClick={() => report.refetch()} loading={report.isFetching}><RefreshCw className="h-4 w-4" />Refresh</Button><Button className="no-print print:hidden" onClick={() => window.print()}><Printer className="h-4 w-4" />Print</Button></>} />

      <div className="grid gap-6 lg:grid-cols-[250px_1fr]">
        {/* report picker */}
        <nav className="print:hidden">
          <div className="lg:hidden"><Select value={key} onChange={e => nav(`/reports/${e.target.value}?${sp.toString()}`)} aria-label="Report">{list.data.map(r => <option key={r.key} value={r.key}>{r.title}</option>)}</Select></div>
          <div className="hidden space-y-5 lg:block">
            {Object.entries(groups).map(([g, items]) => (
              <Fragment key={g}>
                <div>
                  <p className="mb-1.5 px-2 text-[11px] font-semibold uppercase tracking-[0.14em] text-slate-400">{g}</p>
                  <ul className="space-y-0.5">
                    {items.map(r => (
                      <li key={r.key}>
                        <NavLink to={`/reports/${r.key}?${sp.toString()}`} className={({ isActive }) => clsx('block rounded-lg px-3 py-2 text-sm font-medium transition', isActive ? 'bg-brand-700 text-white shadow-sm' : 'text-slate-600 hover:bg-slate-100')}>{r.title}</NavLink>
                      </li>
                    ))}
                  </ul>
                </div>
              </Fragment>
            ))}
          </div>
        </nav>

        <div className="min-w-0 space-y-6">
          <div className="hidden print:block"><h2 className="font-display text-2xl font-semibold">{info.title}</h2><p className="text-sm text-slate-500">{rangeLabel}</p></div>

          <Card className="print:hidden">
            <div className="flex flex-wrap items-end justify-between gap-4">
              <div>
                <h2 className="font-display text-lg font-semibold text-brand-900">{info.title}</h2>
                <p className="text-sm text-slate-500">{info.description}</p>
              </div>
              {info.usesRange ? (
                <div className="flex flex-wrap items-end gap-3">
                  <div className="flex flex-wrap gap-1.5">
                    {presets().map(p => <button key={p.label} onClick={() => setRange(p.from, p.to)} className={clsx('rounded-full border px-3 py-1 text-xs font-medium transition', p.from === from && p.to === to ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 text-slate-600 hover:bg-slate-50')}>{p.label}</button>)}
                  </div>
                  <div className="flex items-center gap-2">
                    <Input type="date" className="!w-40" value={from} max={to} onChange={e => e.target.value && setRange(e.target.value, to)} aria-label="From" />
                    <span className="text-slate-400">to</span>
                    <Input type="date" className="!w-40" value={to} min={from} max={today} onChange={e => e.target.value && setRange(from, e.target.value)} aria-label="To" />
                  </div>
                </div>
              ) : <span className="inline-flex items-center gap-1.5 rounded-full bg-slate-100 px-3 py-1 text-xs font-medium text-slate-600"><Info className="h-3.5 w-3.5" />Snapshot — not affected by dates</span>}
            </div>
          </Card>

          {report.isError && <div role="alert" className="rounded-lg bg-rose-50 px-4 py-3 text-sm text-rose-700 ring-1 ring-rose-200">{errorMessage(report.error)}</div>}
          {report.isLoading && <Loading label="Building report…" />}

          {data && (
            <div className={clsx('space-y-6 transition-opacity', report.isFetching && 'opacity-60')}>
              <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">{data.kpis.map(k => <KpiCard key={k.label} k={k} />)}</div>
              {data.charts.map(c => <ChartView key={c.key} chart={c} />)}
              {data.tables.map(t => <TableView key={t.key} table={t} fileBase={`${data.key}-${info.usesRange ? `${from}_${to}` : istDay()}`} />)}
              {data.notes.length > 0 && (
                <div className="rounded-xl bg-slate-100/70 px-4 py-3 text-xs leading-relaxed text-slate-500">
                  {data.notes.map(n => <p key={n}><Info className="mr-1.5 inline h-3.5 w-3.5 -translate-y-px" />{n}</p>)}
                </div>
              )}
              <p className="text-right text-xs text-slate-400">Generated {dateTime(data.generatedAtUtc)}</p>
            </div>
          )}
        </div>
      </div>
    </>
  )
}

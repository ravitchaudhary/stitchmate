import { useMemo, useState } from 'react'
import { Area, AreaChart, Bar, BarChart, CartesianGrid, Legend, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { ArrowDown, ArrowUp, Download } from 'lucide-react'
import clsx from 'clsx'
import { downloadCsv, fmt, isNumeric, type ReportChartT, type ReportKpi, type ReportTableT } from '../lib/reports'
import { Badge, Button, Card, Empty } from './ui'

const PALETTE = ['#2c4d8a', '#c8963e', '#059669', '#e11d48', '#7c3aed', '#0891b2']
const TONE: Record<ReportKpi['tone'], string> = { neutral: 'border-l-slate-300', good: 'border-l-emerald-500', warn: 'border-l-amber-500', bad: 'border-l-rose-500' }

export function KpiCard({ k }: { k: ReportKpi }) {
  return (
    <div className={clsx('card fade-in border-l-4 p-4', TONE[k.tone])}>
      <p className="text-xs font-medium uppercase tracking-wide text-slate-500">{k.label}</p>
      <p className="mt-1 text-2xl font-semibold text-slate-900">{fmt(k.value, k.format)}</p>
      {k.hint && <p className="mt-0.5 text-xs text-slate-400">{k.hint}</p>}
    </div>
  )
}

const tick = (v: unknown) => {
  const s = String(v)
  if (/^\d{4}-\d{2}-\d{2}$/.test(s)) return new Date(`${s}T00:00:00Z`).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', timeZone: 'UTC' })
  return s.length > 14 ? `${s.slice(0, 13)}…` : s
}

export function ChartView({ chart }: { chart: ReportChartT }) {
  const many = chart.points.length > 7
  const common = { data: chart.points, margin: { left: -8, right: 8, top: 8, bottom: many ? 28 : 4 } }
  const axes = (
    <>
      <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" vertical={false} />
      <XAxis dataKey={chart.xKey} tickFormatter={tick} tick={{ fontSize: 11, fill: '#64748b' }} tickLine={false} axisLine={false} interval={chart.points.length > 16 ? 'preserveStartEnd' : 0} angle={many ? -25 : 0} textAnchor={many ? 'end' : 'middle'} height={many ? 56 : 30} />
      <YAxis tickFormatter={v => fmt(v, chart.format).replace(/\.\d+/, '')} tick={{ fontSize: 11, fill: '#64748b' }} tickLine={false} axisLine={false} width={64} />
      <Tooltip formatter={(v, name) => [fmt(v, chart.format), name]} labelFormatter={tick} contentStyle={{ borderRadius: 10, border: '1px solid #e2e8f0', fontSize: 12 }} cursor={{ fill: '#f1f5f9' }} />
      {chart.series.length > 1 && <Legend wrapperStyle={{ fontSize: 12 }} />}
    </>
  )
  const label = (i: number) => chart.seriesLabels[i] ?? chart.series[i]
  return (
    <Card title={chart.title}>
      {chart.points.length === 0 ? <Empty title="No data in this period" /> : (
        <div className="h-72">
          <ResponsiveContainer>
            {chart.kind === 'line' ? (
              <LineChart {...common}>{axes}{chart.series.map((s, i) => <Line key={s} type="monotone" dataKey={s} name={label(i)} stroke={PALETTE[i % PALETTE.length]} strokeWidth={2.5} dot={false} />)}</LineChart>
            ) : chart.kind === 'area' ? (
              <AreaChart {...common}>{axes}{chart.series.map((s, i) => <Area key={s} type="monotone" dataKey={s} name={label(i)} stroke={PALETTE[i % PALETTE.length]} fill={PALETTE[i % PALETTE.length]} fillOpacity={0.15} strokeWidth={2} />)}</AreaChart>
            ) : (
              <BarChart {...common}>{axes}{chart.series.map((s, i) => <Bar key={s} dataKey={s} name={label(i)} fill={PALETTE[i % PALETTE.length]} stackId={chart.kind === 'stacked' ? 'a' : undefined} radius={chart.kind === 'stacked' ? 0 : [4, 4, 0, 0]} maxBarSize={44} />)}</BarChart>
            )}
          </ResponsiveContainer>
        </div>
      )}
    </Card>
  )
}

const statusTone = (v: string) => (v === 'OK' ? 'green' : v === 'Reorder' ? 'amber' : v === 'Out of stock' ? 'red' : undefined)

export function TableView({ table, fileBase }: { table: ReportTableT; fileBase: string }) {
  const [sort, setSort] = useState<{ col: number; dir: 1 | -1 } | null>(null)
  const rows = useMemo(() => {
    if (!sort) return table.rows
    const { col, dir } = sort
    return [...table.rows].sort((a, b) => {
      const x = a[col], y = b[col]
      if (x === y) return 0
      if (x === null || x === undefined) return 1
      if (y === null || y === undefined) return -1
      return (typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y))) * dir
    })
  }, [table.rows, sort])

  return (
    <Card title={<span>{table.title} <span className="ml-1 font-normal text-slate-400">· {table.rows.length} row{table.rows.length === 1 ? '' : 's'}</span></span>} pad={false}
      actions={<Button size="sm" className="no-print print:hidden" disabled={!table.rows.length} onClick={() => downloadCsv(`${fileBase}-${table.key}`, table)}><Download className="h-3.5 w-3.5" />CSV</Button>}>
      {table.rows.length === 0 ? <Empty title="Nothing to show for this period" /> : (
        <div className="scroll-thin max-h-[28rem] overflow-auto">
          <table className="w-full min-w-[520px] border-collapse">
            <thead className="sticky top-0 border-b border-slate-200 bg-slate-50">
              <tr>
                {table.columns.map((c, i) => (
                  <th key={c} className={clsx('th cursor-pointer select-none hover:text-slate-800', isNumeric(table.formats[i]) && '!text-right')} onClick={() => setSort(s => (s?.col === i ? (s.dir === 1 ? { col: i, dir: -1 } : null) : { col: i, dir: 1 }))}>
                    <span className="inline-flex items-center gap-1">{c}{sort?.col === i && (sort.dir === 1 ? <ArrowUp className="h-3 w-3" /> : <ArrowDown className="h-3 w-3" />)}</span>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {rows.map((r, ri) => (
                <tr key={ri} className="hover:bg-brand-50/40">
                  {r.map((v, i) => {
                    const tone = table.columns[i] === 'Status' && typeof v === 'string' ? statusTone(v) : undefined
                    return <td key={i} className={clsx('td', isNumeric(table.formats[i]) && 'text-right tabular-nums')}>{tone ? <Badge tone={tone}>{v}</Badge> : fmt(v, table.formats[i])}</td>
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Card>
  )
}

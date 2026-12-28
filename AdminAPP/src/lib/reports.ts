import { date, dateTime, money } from './format'

export interface ReportInfo { key: string; title: string; group: string; description: string; usesRange: boolean }
export interface ReportKpi { label: string; value: number; format: string; hint: string | null; tone: 'neutral' | 'good' | 'warn' | 'bad' }
export interface ReportChartT { key: string; title: string; kind: 'bar' | 'stacked' | 'line' | 'area'; xKey: string; series: string[]; seriesLabels: string[]; format: string; points: Record<string, string | number | null>[] }
export interface ReportTableT { key: string; title: string; columns: string[]; formats: string[]; rows: (string | number | boolean | null)[][] }
export interface ReportResultT { key: string; title: string; fromUtc: string | null; toUtc: string | null; generatedAtUtc: string; kpis: ReportKpi[]; charts: ReportChartT[]; tables: ReportTableT[]; notes: string[] }

const n = (v: number, max = 1) => v.toLocaleString('en-IN', { maximumFractionDigits: max })

/** Human-readable cell/KPI formatting. */
export function fmt(v: unknown, format: string): string {
  if (v === null || v === undefined || v === '') return '—'
  if (typeof v === 'string' && !['date', 'datetime'].includes(format)) return v
  switch (format) {
    case 'money': return money(Number(v))
    case 'percent': return `${n(Number(v))}%`
    case 'days': return `${n(Number(v))} d`
    case 'hours': return `${n(Number(v))} h`
    case 'meters': return `${n(Number(v), 2)} m`
    case 'int': return n(Number(v), 0)
    case 'number': return n(Number(v))
    case 'date': return date(String(v))
    case 'datetime': return dateTime(String(v))
    default: return String(v)
  }
}

export const isNumeric = (format: string) => !['text', 'date', 'datetime'].includes(format)

/** IST calendar day (the business's local day) as yyyy-MM-dd. */
export const istDay = (d = new Date()) => new Date(d.getTime() + 330 * 60000).toISOString().slice(0, 10)
export const addDays = (day: string, delta: number) => { const d = new Date(`${day}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + delta); return d.toISOString().slice(0, 10) }

export function presets(): { label: string; from: string; to: string }[] {
  const today = istDay()
  const [y, m] = today.split('-').map(Number)
  const monthStart = `${y}-${String(m).padStart(2, '0')}-01`
  const lastMonthEnd = addDays(monthStart, -1)
  return [
    { label: 'Today', from: today, to: today },
    { label: 'Last 7 days', from: addDays(today, -6), to: today },
    { label: 'Last 30 days', from: addDays(today, -29), to: today },
    { label: 'This month', from: monthStart, to: today },
    { label: 'Last month', from: `${lastMonthEnd.slice(0, 7)}-01`, to: lastMonthEnd },
    { label: 'Last 90 days', from: addDays(today, -89), to: today },
  ]
}

/**
 * CSV with a UTF-8 BOM so Excel opens it correctly. Text cells that start with = + - @ are prefixed with an apostrophe:
 * customer names and defect notes are user-entered, and a cell like =HYPERLINK(...) would otherwise run as a formula in Excel.
 */
export function toCsv(t: ReportTableT): string {
  const esc = (v: unknown, numeric: boolean) => {
    if (v === null || v === undefined) return ''
    let s = String(v)
    if (!numeric && /^[=+\-@\t\r]/.test(s)) s = `'${s}`
    return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s
  }
  const lines = [t.columns.map(c => esc(c, false)).join(',')]
  for (const row of t.rows) lines.push(row.map(v => esc(v, typeof v === "number")).join(","))
  return '﻿' + lines.join('\r\n')
}

export function downloadCsv(name: string, t: ReportTableT) {
  const url = URL.createObjectURL(new Blob([toCsv(t)], { type: 'text/csv;charset=utf-8' }))
  const a = Object.assign(document.createElement('a'), { href: url, download: name.replace(/[^a-z0-9._-]+/gi, '-') + '.csv' })
  document.body.appendChild(a); a.click(); a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

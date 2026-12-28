import { ArrowDownRight, ArrowUpRight, Minus } from 'lucide-react'
import clsx from 'clsx'

/** "▲ 12% vs yesterday". Green when the change is good, red when it is bad (for cancellations, lower is better). */
export function Delta({ current, previous, pct, label, lowerIsBetter }: { current?: number; previous?: number | null; pct?: number | null; label?: string | null; lowerIsBetter?: boolean }) {
  const p = pct !== undefined ? pct : previous == null || current === undefined ? null : previous === 0 ? (current === 0 ? 0 : null) : ((current - previous) / previous) * 100
  if (p === null || p === undefined) return label && previous === 0 ? <span className="text-xs text-slate-400">no {label} to compare</span> : <span className="text-xs text-slate-400">—</span>
  const flat = Math.abs(p) < 0.5
  const good = flat ? null : lowerIsBetter ? p < 0 : p > 0
  const Icon = flat ? Minus : p > 0 ? ArrowUpRight : ArrowDownRight
  return (
    <span className="inline-flex items-center gap-1 text-xs">
      <span className={clsx('inline-flex items-center gap-0.5 rounded-full px-1.5 py-0.5 font-semibold', good === null ? 'bg-slate-100 text-slate-500' : good ? 'bg-emerald-50 text-emerald-700' : 'bg-rose-50 text-rose-700')}>
        <Icon className="h-3 w-3" />{Math.abs(p).toLocaleString('en-IN', { maximumFractionDigits: 0 })}%
      </span>
      {label && <span className="text-slate-400">vs {label}</span>}
    </span>
  )
}

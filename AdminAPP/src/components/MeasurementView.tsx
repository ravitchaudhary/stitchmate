import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ArrowRight, CheckCircle2, PenLine } from 'lucide-react'
import clsx from 'clsx'
import { get } from '../lib/api'
import { dateTime, humanize } from '../lib/format'
import type { MeasurementVersionT } from '../lib/types'
import { Badge, Loading, StatusBadge } from './ui'
import { Photo } from './Photo'

const sourceLabel: Record<string, string> = { CustomerEntered: 'Customer submitted', AssistantTailorVerified: 'Assistant tailor verified', AdminCorrected: 'Admin corrected' }

export function VersionTable({ v }: { v: MeasurementVersionT }) {
  return (
    <div className="overflow-hidden rounded-xl border border-slate-200">
      <table className="w-full text-sm">
        <thead className="bg-slate-50 text-xs uppercase tracking-wide text-slate-500">
          <tr><th className="px-4 py-2.5 text-left">Measurement</th><th className="px-4 py-2.5 text-left">Value</th><th className="px-4 py-2.5 text-left">Status</th><th className="px-4 py-2.5 text-left">Reason</th></tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {v.values.map(m => (
            <tr key={m.code} className={clsx(m.originalValue != null && 'bg-amber-50/60')}>
              <td className="px-4 py-2.5 font-medium text-slate-700">{m.label}</td>
              <td className="px-4 py-2.5">
                {m.originalValue != null ? (
                  <span className="inline-flex items-center gap-2"><span className="text-slate-400 line-through">{m.originalValue} {m.originalUnit}</span><ArrowRight className="h-3.5 w-3.5 text-slate-400" /><b className="text-amber-700">{m.value} {m.unit}</b></span>
                ) : <span>{m.value} {m.unit}</span>}
              </td>
              <td className="px-4 py-2.5"><StatusBadge status={m.verificationStatus === 'Unverified' ? 'Pending' : m.verificationStatus} /></td>
              <td className="px-4 py-2.5 text-slate-500"><span className="flex items-center gap-2">{m.photoId && <Photo id={m.photoId} size={36} />}{m.reason ?? (m.photoId ? '' : '—')}</span></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** Full version history for a measurement set. Original customer values are never lost. */
export function MeasurementHistory({ setId, initialVersionId }: { setId: string; initialVersionId?: string }) {
  const { data, isLoading } = useQuery({ queryKey: ['mhistory', setId], queryFn: () => get<MeasurementVersionT[]>(`/admin/measurements/sets/${setId}/history`) })
  const [sel, setSel] = useState<string | undefined>(initialVersionId)
  if (isLoading || !data) return <Loading />
  const current = data.find(v => v.id === sel) ?? data[data.length - 1]
  return (
    <div className="space-y-4">
      <ol className="flex flex-wrap gap-2">
        {data.map(v => (
          <li key={v.id}>
            <button onClick={() => setSel(v.id)} className={clsx('flex items-center gap-2 rounded-lg border px-3 py-2 text-left text-xs transition', v.id === current.id ? 'border-brand-500 bg-brand-50' : 'border-slate-200 hover:bg-slate-50')}>
              {v.source === 'CustomerEntered' ? <PenLine className="h-4 w-4 text-slate-400" /> : <CheckCircle2 className="h-4 w-4 text-emerald-500" />}
              <span><b className="block text-slate-800">v{v.versionNumber} · {sourceLabel[v.source]}</b><span className="text-slate-500">{dateTime(v.createdAtUtc)}</span></span>
            </button>
          </li>
        ))}
      </ol>
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <StatusBadge status={current.status} />
        {current.isLocked && <Badge>Locked</Badge>}
        <span className="text-slate-500">{humanize(current.garmentName)}</span>
      </div>
      <VersionTable v={current} />
    </div>
  )
}

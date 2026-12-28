import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Download, RefreshCw, Search, ShieldAlert, ShieldCheck, ShieldQuestion, X } from 'lucide-react'
import clsx from 'clsx'
import { api, errorMessage, get } from '../lib/api'
import { dateTime, humanize } from '../lib/format'
import { addDays, istDay } from '../lib/reports'
import type { Paged } from '../lib/types'
import { Badge, Button, Card, DataTable, Input, KV, Loading, Modal, PageHeader, Pager, Select } from '../components/ui'

interface Row { id: string; atUtc: string; userId: string | null; userName: string | null; role: string | null; action: string; entityName: string; entityId: string | null; summary: string; reason: string | null; ipAddress: string | null; integrity: 'ok' | 'tampered' | 'unsealed' }
interface Detail { row: Row; changes: { field: string; old: string | null; new: string | null }[]; rawOld: string | null; rawNew: string | null; correlationId: string | null }
interface Facets { actions: string[]; entities: string[]; roles: string[]; users: { id: string; name: string }[] }
interface Integrity { checked: number; ok: number; tampered: number; unsealed: number; tamperedIds: string[]; fromUtc: string; toUtc: string }

const CATEGORIES = [['', 'Everything'], ['security', 'Security'], ['catalog', 'Catalogue & pricing'], ['people', 'People'], ['orders', 'Orders'], ['measurements', 'Measurements'], ['payments', 'Payments'], ['settings', 'Settings'], ['photos', 'Photos']] as const

const tone = (a: string): 'red' | 'green' | 'blue' | 'amber' | 'slate' =>
  /Failed|Deleted|Tamper|Reuse/.test(a) ? 'red' : /Created|Succeeded|Approved/.test(a) ? 'green' : /Updated|Changed/.test(a) ? 'blue' : /Reset|Revoked|Exception|Refund|Exported/.test(a) ? 'amber' : 'slate'

function Seal({ v }: { v: Row['integrity'] }) {
  if (v === 'ok') return <span title="Seal verified: unchanged since it was written"><ShieldCheck className="h-4 w-4 text-emerald-600" /></span>
  if (v === 'tampered') return <span title="This entry was altered after it was written"><ShieldAlert className="h-4 w-4 text-rose-600" /></span>
  return <span title="Written before sealing was enabled"><ShieldQuestion className="h-4 w-4 text-slate-400" /></span>
}

export default function Audit() {
  const [sp, setSp] = useSearchParams()
  const [open, setOpen] = useState<string | null>(null)
  const [check, setCheck] = useState<Integrity | null>(null)
  const [busy, setBusy] = useState<'verify' | 'export' | null>(null)
  const [msg, setMsg] = useState('')
  const [q, setQ] = useState(sp.get('q') ?? '')

  const f = { from: sp.get('from') ?? '', to: sp.get('to') ?? '', category: sp.get('category') ?? '', action: sp.get('action') ?? '', entity: sp.get('entity') ?? '', entityId: sp.get('entityId') ?? '', userId: sp.get('userId') ?? '', role: sp.get('role') ?? '', q: sp.get('q') ?? '' }
  const page = Number(sp.get('page') ?? 1)
  const params = Object.fromEntries(Object.entries(f).filter(([, v]) => v))
  const set = (patch: Record<string, string>) => { const n = new URLSearchParams(sp); for (const [k, v] of Object.entries(patch)) v ? n.set(k, v) : n.delete(k); if (!('page' in patch)) n.delete('page'); setSp(n, { replace: true }) }

  const facets = useQuery({ queryKey: ['audit-facets'], queryFn: () => get<Facets>('/admin/audit-logs/facets'), staleTime: 60_000 })
  const list = useQuery({ queryKey: ['audit', params, page], queryFn: () => get<Paged<Row>>('/admin/audit-logs', { ...params, page, pageSize: 25 }), placeholderData: keepPreviousData })
  const detail = useQuery({ enabled: !!open, queryKey: ['audit-detail', open], queryFn: () => get<Detail>(`/admin/audit-logs/${open}`) })

  const today = istDay()
  const presets: [string, string, string][] = [['Today', today, today], ['7 days', addDays(today, -6), today], ['30 days', addDays(today, -29), today], ['All time', '', '']]
  const hasFilters = Object.values(f).some(Boolean)

  const verify = async () => {
    setBusy('verify'); setMsg('')
    try { setCheck(await get<Integrity>('/admin/audit-logs/verify', { from: f.from || addDays(today, -29), to: f.to || today })) }
    catch (e) { setMsg(errorMessage(e)) } finally { setBusy(null) }
  }
  const exportCsv = async () => {
    setBusy('export'); setMsg('')
    try {
      const r = await api.get('/admin/audit-logs/export', { params, responseType: 'blob' })
      const url = URL.createObjectURL(r.data as Blob)
      const a = Object.assign(document.createElement('a'), { href: url, download: `audit-log-${today}.csv` })
      document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000)
      setMsg(`Exported ${r.headers['x-row-count'] ?? ''} entries (this export is itself recorded in the log).`)
      list.refetch()
    } catch (e) { setMsg(errorMessage(e)) } finally { setBusy(null) }
  }

  return (
    <>
      <PageHeader title="Audit log" subtitle="A sealed, append-only record of who changed what and when: pricing, rules, people, orders, measurements, payments, settings and sign-ins."
        actions={<><Button onClick={verify} loading={busy === 'verify'}><ShieldCheck className="h-4 w-4" />Verify integrity</Button><Button onClick={exportCsv} loading={busy === 'export'}><Download className="h-4 w-4" />Export CSV</Button><Button onClick={() => list.refetch()}><RefreshCw className="h-4 w-4" /></Button></>} />

      {msg && <div className="mb-4 rounded-lg bg-slate-100 px-4 py-2.5 text-sm text-slate-600">{msg}</div>}
      {check && (
        <div role="status" className={clsx('mb-4 flex items-start justify-between gap-4 rounded-lg px-4 py-3 text-sm ring-1', check.tampered ? 'bg-rose-50 text-rose-800 ring-rose-200' : 'bg-emerald-50 text-emerald-800 ring-emerald-200')}>
          <div>
            {check.tampered
              ? <><b>{check.tampered} entr{check.tampered === 1 ? 'y has' : 'ies have'} been altered</b> since being written. Treat this as a security incident.<div className="mt-1 text-xs">{check.tamperedIds.slice(0, 5).map(id => <button key={id} className="mr-3 underline" onClick={() => setOpen(id)}>{id.slice(0, 8)}…</button>)}</div></>
              : <><b>No tampering found.</b> Checked {check.checked} entries ({check.ok} sealed and intact{check.unsealed ? `, ${check.unsealed} older entries predate sealing` : ''}).</>}
          </div>
          <button onClick={() => setCheck(null)} aria-label="Dismiss"><X className="h-4 w-4" /></button>
        </div>
      )}

      <Card className="mb-5">
        <div className="mb-4 flex flex-wrap gap-1.5">
          {CATEGORIES.map(([k, l]) => <button key={k} onClick={() => set({ category: k })} className={clsx('rounded-full border px-3 py-1 text-xs font-medium transition', f.category === k ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 text-slate-600 hover:bg-slate-50')}>{l}</button>)}
        </div>
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-6">
          <form className="relative md:col-span-2" onSubmit={e => { e.preventDefault(); set({ q }) }}>
            <Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-400" />
            <Input className="!pl-9" placeholder="Search entries, ids, reasons…" value={q} onChange={e => setQ(e.target.value)} onBlur={() => q !== f.q && set({ q })} />
          </form>
          <Select value={f.userId} onChange={e => set({ userId: e.target.value })} aria-label="User"><option value="">Anyone</option>{facets.data?.users.map(u => <option key={u.id} value={u.id}>{u.name}</option>)}</Select>
          <Select value={f.role} onChange={e => set({ role: e.target.value })} aria-label="Role"><option value="">Any role</option>{facets.data?.roles.map(r => <option key={r} value={r}>{humanize(r)}</option>)}</Select>
          <Select value={f.action} onChange={e => set({ action: e.target.value })} aria-label="Action"><option value="">Any action</option>{facets.data?.actions.map(a => <option key={a} value={a}>{humanize(a)}</option>)}</Select>
          <Select value={f.entity} onChange={e => set({ entity: e.target.value })} aria-label="Entity"><option value="">Any record type</option>{facets.data?.entities.map(a => <option key={a} value={a}>{humanize(a)}</option>)}</Select>
        </div>
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <div className="flex gap-1.5">{presets.map(([l, a, b]) => <button key={l} onClick={() => set({ from: a, to: b })} className={clsx('rounded-full border px-3 py-1 text-xs font-medium transition', f.from === a && f.to === b ? 'border-brand-600 bg-brand-50 text-brand-700' : 'border-slate-200 text-slate-600 hover:bg-slate-50')}>{l}</button>)}</div>
          <Input type="date" className="!w-40" value={f.from} max={f.to || today} onChange={e => set({ from: e.target.value })} aria-label="From" />
          <span className="text-slate-400">to</span>
          <Input type="date" className="!w-40" value={f.to} min={f.from} max={today} onChange={e => set({ to: e.target.value })} aria-label="To" />
          {f.entityId && <span className="inline-flex items-center gap-1.5 rounded-full bg-brand-50 px-3 py-1 text-xs font-medium text-brand-700">History of {humanize(f.entity || 'record')} {f.entityId.slice(0, 8)}…<button onClick={() => set({ entityId: '', entity: '' })} aria-label="Clear"><X className="h-3 w-3" /></button></span>}
          {hasFilters && <button className="text-xs font-medium text-slate-500 underline" onClick={() => { setQ(''); setSp({}, { replace: true }) }}>Clear all filters</button>}
        </div>
      </Card>

      <Card pad={false}>
        {list.isLoading || !list.data ? <Loading /> : list.isError ? <div className="p-6 text-sm text-rose-600">{errorMessage(list.error)}</div> : (
          <>
            <DataTable rows={list.data.items} rowKey={r => r.id} onRowClick={r => setOpen(r.id)} columns={[
              { header: 'When', cell: r => dateTime(r.atUtc), className: 'whitespace-nowrap text-slate-500' },
              { header: 'Who', cell: r => <div><p className="font-medium text-slate-800">{r.userName ?? <span className="text-slate-400">System / not signed in</span>}</p><p className="text-xs text-slate-400">{humanize(r.role)}</p></div> },
              { header: 'Action', cell: r => <Badge tone={tone(r.action)}>{humanize(r.action)}</Badge> },
              { header: 'Record', cell: r => <div><p>{humanize(r.entityName)}</p>{r.entityId && <p className="font-mono text-[11px] text-slate-400">{r.entityId.slice(0, 8)}</p>}</div> },
              { header: 'What happened', cell: r => <span className="line-clamp-2 max-w-md text-slate-600">{r.summary}</span> },
              { header: 'IP', cell: r => <span className="font-mono text-xs text-slate-400">{r.ipAddress ?? '—'}</span> },
              { header: '', cell: r => <Seal v={r.integrity} /> },
            ]} />
            <Pager page={page} pageSize={25} total={list.data.total} onChange={p => set({ page: String(p) })} />
          </>
        )}
      </Card>

      <Modal open={!!open} wide title="Audit entry" onClose={() => setOpen(null)} footer={detail.data?.row.entityId ? <Button onClick={() => { const r = detail.data!.row; setOpen(null); set({ entity: r.entityName, entityId: r.entityId! }) }}>Show history of this record</Button> : undefined}>
        {!detail.data ? <Loading /> : (
          <>
            <div className="flex flex-wrap items-center gap-2"><Badge tone={tone(detail.data.row.action)}>{humanize(detail.data.row.action)}</Badge><Seal v={detail.data.row.integrity} /><span className="text-sm text-slate-500">{detail.data.row.integrity === 'ok' ? 'Seal verified' : detail.data.row.integrity === 'tampered' ? 'ALTERED after it was written' : 'Not sealed (older entry)'}</span></div>
            <p className="text-base font-medium text-slate-800">{detail.data.row.summary}</p>
            <dl className="grid grid-cols-2 gap-4 rounded-xl bg-slate-50 p-4 sm:grid-cols-3">
              <KV label="When">{dateTime(detail.data.row.atUtc)}</KV>
              <KV label="Who">{detail.data.row.userName ?? '—'}</KV>
              <KV label="Role">{humanize(detail.data.row.role) || '—'}</KV>
              <KV label="Record">{humanize(detail.data.row.entityName)}</KV>
              <KV label="Record id"><span className="break-all font-mono text-xs">{detail.data.row.entityId ?? '—'}</span></KV>
              <KV label="IP address"><span className="font-mono text-xs">{detail.data.row.ipAddress ?? '—'}</span></KV>
              <KV label="Request id"><span className="break-all font-mono text-xs">{detail.data.correlationId ?? '—'}</span></KV>
            </dl>
            {detail.data.row.reason && <div className="rounded-lg bg-amber-50 px-4 py-3 text-sm text-amber-900 ring-1 ring-amber-200"><b>Reason: </b>{detail.data.row.reason}</div>}
            {detail.data.changes.length > 0 && (
              <div className="overflow-hidden rounded-xl border border-slate-200">
                <table className="w-full text-sm">
                  <thead className="bg-slate-50 text-xs uppercase tracking-wide text-slate-500"><tr><th className="px-4 py-2.5 text-left">Field</th><th className="px-4 py-2.5 text-left">Before</th><th className="px-4 py-2.5 text-left">After</th></tr></thead>
                  <tbody className="divide-y divide-slate-100">
                    {detail.data.changes.map(c => (
                      <tr key={c.field}><td className="px-4 py-2.5 font-medium text-slate-700">{humanize(c.field)}</td>
                        <td className="px-4 py-2.5 text-slate-400">{c.old === null ? '—' : <span className={c.new !== null ? 'line-through' : ''}>{c.old}</span>}</td>
                        <td className="px-4 py-2.5 font-medium text-slate-800">{c.new === null ? '—' : c.new}</td></tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </Modal>
    </>
  )
}

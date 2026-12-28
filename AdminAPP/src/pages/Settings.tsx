import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { History, RotateCcw } from 'lucide-react'
import clsx from 'clsx'
import { get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { Badge, Button, Card, Field, Input, Loading, Modal, PageHeader, Textarea } from '../components/ui'

interface Setting { key: string; group: string; label: string; description: string; kind: 'percent' | 'int' | 'decimal' | 'bool' | 'text' | 'secret'; unit: string | null; value: string; default: string; isDefault: boolean; min: number | null; max: number | null }

const show = (s: Setting, v: string) => (s.kind === 'bool' ? (v === 'true' ? 'On' : 'Off') : s.kind === 'secret' ? (v ? '••••••••' : 'Not set') : s.kind === 'text' ? (v || 'Not set') : `${v}${s.unit ? ` ${s.unit}` : ''}`)

function problem(s: Setting, v: string): string | null {
  if (s.kind === 'bool') return null
  if (s.kind === 'text' || s.kind === 'secret') return v.length > 200 ? 'Too long' : null
  if (v.trim() === '' || Number.isNaN(Number(v))) return 'Enter a number'
  if (s.kind === 'int' && !Number.isInteger(Number(v))) return 'Whole numbers only'
  if (s.kind !== 'int' && Math.round(Number(v) * 100) / 100 !== Number(v)) return 'At most 2 decimals'
  if ((s.min != null && Number(v) < s.min) || (s.max != null && Number(v) > s.max)) return `Between ${s.min} and ${s.max}`
  return null
}

function Switch({ on, onChange, label }: { on: boolean; onChange: (v: boolean) => void; label: string }) {
  return (
    <button type="button" role="switch" aria-checked={on} aria-label={label} onClick={() => onChange(!on)}
      className={clsx('relative h-6 w-11 shrink-0 rounded-full transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-500', on ? 'bg-brand-600' : 'bg-slate-300')}>
      <span className={clsx('absolute top-0.5 h-5 w-5 rounded-full bg-white shadow transition', on ? 'left-[22px]' : 'left-0.5')} />
    </button>
  )
}

function TestEmail({ unsaved }: { unsaved: boolean }) {
  const [to, setTo] = useState('')
  const send = useAction(() => post('/admin/settings/email/test', { to: to.trim() }), { success: 'Test email sent. Check the inbox (and spam).' })
  return (
    <div className="flex flex-wrap items-end gap-3 border-t border-slate-100 bg-slate-50/60 px-5 py-4">
      <div className="w-72"><Field label="Send a test email to"><Input type="email" value={to} placeholder="you@email.com" onChange={e => setTo(e.target.value)} /></Field></div>
      <Button className="mb-4" loading={send.isPending} disabled={!to.includes('@') || unsaved} onClick={() => send.mutate()}>Send test email</Button>
      <p className="mb-4 text-xs text-slate-500">{unsaved ? 'Save the changes first: the test uses the saved settings.' : 'Uses the saved settings, so you can tell whether customers will receive their codes.'}</p>
    </div>
  )
}

export default function Settings() {
  const { data, isLoading, refetch } = useQuery({ queryKey: ['settings'], queryFn: () => get<Setting[]>('/admin/settings') })
  const [draft, setDraft] = useState<Record<string, string>>({})
  const [asking, setAsking] = useState(false)
  const [reason, setReason] = useState('')

  const value = (s: Setting) => draft[s.key] ?? s.value
  const changed = useMemo(() => (data ?? []).filter(s => draft[s.key] !== undefined && draft[s.key].trim() !== s.value), [data, draft])
  const invalid = changed.some(s => problem(s, value(s)))
  const groups = useMemo(() => (data ?? []).reduce<Record<string, Setting[]>>((a, s) => ((a[s.group] ??= []).push(s), a), {}), [data])

  const save = useAction(() => put('/admin/settings', { values: Object.fromEntries(changed.map(s => [s.key, value(s).trim()])), reason: reason.trim() }), {
    success: 'Settings saved', invalidate: [['features'], ['dashboard'], ['report-list'], ['settings'], ['audit'], ['audit-facets']], onDone: () => { setDraft({}); setAsking(false); setReason(''); refetch() },
  })

  if (isLoading || !data) return <Loading />
  return (
    <>
      <PageHeader title="Settings" subtitle="Business policies that change how the platform behaves. Every change is validated, needs a reason and is recorded in the audit log."
        actions={<Link to="/audit?category=settings" className="btn btn-secondary"><History className="h-4 w-4" />Change history</Link>} />

      <div className="space-y-6 pb-24">
        {Object.entries(groups).map(([group, items]) => (
          <Card key={group} title={group} pad={false}>
            <ul className="divide-y divide-slate-100">
              {items.map(s => {
                const v = value(s); const err = draft[s.key] !== undefined ? problem(s, v) : null; const isChanged = changed.includes(s)
                return (
                  <li key={s.key} className={clsx('flex flex-wrap items-center justify-between gap-4 px-5 py-4', isChanged && 'bg-amber-50/50')}>
                    <div className="min-w-0 flex-1 basis-80">
                      <p className="flex items-center gap-2 text-sm font-semibold text-slate-800">{s.label}{isChanged && <Badge tone="amber">Unsaved</Badge>}{!s.isDefault && !isChanged && <Badge tone="blue">Customised</Badge>}</p>
                      <p className="mt-0.5 text-sm text-slate-500">{s.description}</p>
                      {s.kind !== 'secret' && <p className="mt-1 text-xs text-slate-400">Default: {show(s, s.default)}</p>}
                    </div>
                    <div className="flex items-center gap-3">
                      {s.kind !== 'secret' && (s.value !== s.default || v !== s.default) && v !== s.default && (
                        <button className="text-xs font-medium text-slate-400 underline hover:text-slate-600" onClick={() => setDraft(d => ({ ...d, [s.key]: s.default }))} title={`Reset to ${show(s, s.default)}`}><RotateCcw className="mr-1 inline h-3 w-3" />Reset</button>
                      )}
                      {s.kind === 'bool' ? <Switch on={v === 'true'} onChange={b => setDraft(d => ({ ...d, [s.key]: String(b) }))} label={s.label} /> : (
                        <div className={s.kind === 'text' || s.kind === 'secret' ? 'w-72' : 'w-40'}>
                          <div className="relative">
                            <Input type={s.kind === 'text' ? 'text' : s.kind === 'secret' ? 'password' : 'number'} autoComplete={s.kind === 'secret' ? 'new-password' : 'off'} placeholder={s.kind === 'secret' ? 'Not set' : undefined} inputMode={s.kind === 'text' || s.kind === 'secret' ? undefined : 'decimal'} step={s.kind === 'int' ? 1 : 0.01} min={s.min ?? undefined} max={s.max ?? undefined} value={v} aria-label={s.label}
                              onChange={e => setDraft(d => ({ ...d, [s.key]: e.target.value }))} className={clsx(s.unit && '!pr-14', err && '!border-rose-400')} />
                            {s.unit && <span className="pointer-events-none absolute right-3 top-2 text-sm text-slate-400">{s.unit}</span>}
                          </div>
                          {err && <p className="mt-1 text-xs text-rose-600">{err}</p>}
                        </div>
                      )}
                    </div>
                  </li>
                )
              })}
            </ul>
            {group === 'Email' && <TestEmail unsaved={changed.some(c => c.group === 'Email')} />}
          </Card>
        ))}
      </div>

      {changed.length > 0 && (
        <div className="fixed inset-x-0 bottom-0 z-30 border-t border-slate-200 bg-white/95 px-6 py-3 shadow-pop backdrop-blur lg:left-64">
          <div className="mx-auto flex max-w-7xl items-center justify-between gap-3">
            <p className="text-sm text-slate-600"><b>{changed.length}</b> unsaved change{changed.length === 1 ? '' : 's'}</p>
            <div className="flex gap-2"><Button onClick={() => setDraft({})}>Discard</Button><Button variant="primary" disabled={invalid} onClick={() => setAsking(true)}>Review & save</Button></div>
          </div>
        </div>
      )}

      <Modal open={asking} title="Confirm changes" onClose={() => setAsking(false)}
        footer={<><Button onClick={() => setAsking(false)}>Back</Button><Button variant="primary" disabled={reason.trim().length < 3} loading={save.isPending} onClick={() => save.mutate()}>Save changes</Button></>}>
        <ul className="space-y-2 rounded-xl bg-slate-50 p-4 text-sm">
          {changed.map(s => <li key={s.key} className="flex items-center justify-between gap-3"><span className="font-medium text-slate-700">{s.label}</span><span><span className="text-slate-400 line-through">{show(s, s.value)}</span> <span className="mx-1 text-slate-400">→</span> <b className="text-slate-900">{show(s, value(s).trim())}</b></span></li>)}
        </ul>
        <Field label="Why are you changing this? (recorded in the audit log)"><Textarea autoFocus value={reason} onChange={e => setReason(e.target.value)} placeholder="e.g. Festival-season promotion approved by the owner" /></Field>
      </Modal>
    </>
  )
}

import { useEffect, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import clsx from 'clsx'
import { Check, Lock, RotateCcw, ShieldAlert, ShieldCheck, UserCog, Users } from 'lucide-react'
import { get, put, post } from '../lib/api'
import { useAction } from '../lib/hooks'
import { dateTime, humanize } from '../lib/format'
import { useAuth } from '../lib/auth'
import { Badge, Button, Card, Field, Loading, PageHeader, Tabs, Textarea } from '../components/ui'
import ChangeRoleDialog from '../components/ChangeRoleDialog'

interface Perm { key: string; name: string; description: string; sensitive: boolean; adminOnly: boolean; needs: string[] }
interface Module { name: string; permissions: Perm[] }
interface Member { id: string; fullName: string; email: string; isActive: boolean; lastLoginUtc: string | null }
interface RoleT { role: string; name: string; description: string; kind: 'admin' | 'configurable' | 'fixed'; permissions: string[]; defaults: string[]; isCustomised: boolean; changedAtUtc: string | null; activeMembers: number; members: Member[] }
interface Overview { modules: Module[]; roles: RoleT[] }

function Switch({ on, disabled, onChange, label }: { on: boolean; disabled?: boolean; onChange: (v: boolean) => void; label: string }) {
  return (
    <button type="button" role="switch" aria-checked={on} aria-label={label} disabled={disabled} onClick={() => onChange(!on)}
      className={clsx('relative h-6 w-11 shrink-0 rounded-full transition', on ? 'bg-brand-600' : 'bg-slate-300', disabled && 'cursor-not-allowed opacity-50')}>
      <span className={clsx('absolute top-0.5 h-5 w-5 rounded-full bg-white shadow transition-all', on ? 'left-[22px]' : 'left-0.5')} />
    </button>
  )
}

export default function Roles() {
  const { user } = useAuth()
  const qc = useQueryClient()
  const { data, isLoading } = useQuery({ queryKey: ['access'], queryFn: () => get<Overview>('/admin/access/roles') })
  const [tab, setTab] = useState<'roles' | 'matrix'>('roles')
  const [sel, setSel] = useState('OrderManager')
  const [draft, setDraft] = useState<string[]>([])
  const [reason, setReason] = useState('')
  const [moving, setMoving] = useState<Member | null>(null)

  const role = data?.roles.find(r => r.role === sel)
  useEffect(() => { if (role) { setDraft(role.permissions); setReason('') } }, [role?.role, role?.permissions.join('|')]) // eslint-disable-line react-hooks/exhaustive-deps

  const perms = useMemo(() => data?.modules.flatMap(m => m.permissions) ?? [], [data])
  const byKey = useMemo(() => Object.fromEntries(perms.map(p => [p.key, p])), [perms])
  const editable = role?.kind === 'configurable'
  const added = role ? draft.filter(k => !role.permissions.includes(k)) : []
  const removed = role ? role.permissions.filter(k => !draft.includes(k)) : []
  const dirty = added.length + removed.length > 0

  // Turning something on also turns on what it needs; turning something off also turns off what depends on it.
  const toggle = (k: string, on: boolean) => setDraft(d => {
    const s = new Set(d)
    if (on) { const add = (x: string) => { s.add(x); byKey[x].needs.forEach(add) }; add(k) }
    else { const drop = (x: string) => { s.delete(x); perms.filter(p => p.needs.includes(x)).forEach(p => s.has(p.key) && drop(p.key)) }; drop(k) }
    return [...s]
  })

  const done = (r: Overview) => { qc.setQueryData(['access'], r); qc.invalidateQueries({ queryKey: ['audit'] }) }
  const save = useAction(() => put<Overview>(`/admin/access/roles/${sel}`, { permissions: draft, reason }), { success: 'Permissions saved. They apply immediately.', onDone: done })
  const reset = useAction(() => post<Overview>(`/admin/access/roles/${sel}/reset`, { reason: reason || 'Restored the default permissions' }), { success: 'Restored the default permissions', onDone: done })

  if (isLoading || !data || !role) return <Loading />
  const total = perms.length

  return (
    <>
      <PageHeader title="Roles & permissions" subtitle="Decide what each role can see and do. Changes apply within seconds, need a reason, and are recorded in the audit log." />
      <Tabs tabs={[{ id: 'roles', label: 'Roles' }, { id: 'matrix', label: 'Access matrix' }]} value={tab} onChange={setTab} />

      {tab === 'matrix' ? <Matrix data={data} /> : (
        <div className="mt-6 grid gap-6 lg:grid-cols-[300px_1fr]">
          <ul className="space-y-2">
            {data.roles.map(r => (
              <li key={r.role}>
                <button onClick={() => { if (dirty && !confirm('Discard your unsaved changes?')) return; setSel(r.role) }}
                  className={clsx('w-full rounded-xl border px-4 py-3 text-left transition', sel === r.role ? 'border-brand-500 bg-brand-50 shadow-sm' : 'border-slate-200 bg-white hover:bg-slate-50')}>
                  <span className="flex items-center justify-between gap-2"><span className="font-medium text-slate-800">{r.name}</span>
                    {r.kind === 'admin' ? <Badge tone="blue">Full access</Badge> : r.kind === 'fixed' ? <Badge>Fixed</Badge> : r.isCustomised ? <Badge tone="amber">Customised</Badge> : null}</span>
                  <span className="mt-1 flex items-center gap-3 text-xs text-slate-400">
                    <span className="inline-flex items-center gap-1"><Users className="h-3 w-3" />{r.activeMembers} active</span>
                    {r.kind !== 'fixed' && <span className="inline-flex items-center gap-1"><ShieldCheck className="h-3 w-3" />{r.permissions.length} of {total}</span>}
                  </span>
                </button>
              </li>
            ))}
          </ul>

          <div className="min-w-0 space-y-6">
            <Card>
              <h2 className="font-display text-lg font-semibold text-brand-900">{role.name}</h2>
              <p className="mt-1 text-sm text-slate-500">{role.description}</p>
              {role.kind === 'admin' && <p className="mt-3 flex items-center gap-2 rounded-lg bg-brand-50 px-3 py-2 text-sm text-brand-800"><Lock className="h-4 w-4" />Admins always hold every permission. This protects you from locking yourself out.</p>}
              {role.changedAtUtc && <p className="mt-2 text-xs text-slate-400">Last customised {dateTime(role.changedAtUtc)}</p>}
            </Card>

            <Card title={`People in this role (${role.members.length})`} pad={false}>
              {role.members.length === 0 ? <p className="px-5 py-6 text-sm text-slate-400">No one has this role yet. Add staff on the Staff page.</p> : (
                <ul className="divide-y divide-slate-100">
                  {role.members.map(m => (
                    <li key={m.id} className="flex items-center justify-between gap-3 px-5 py-3">
                      <div className="min-w-0"><p className="truncate text-sm font-medium text-slate-800">{m.fullName}{m.id === user?.id && <span className="ml-2 text-xs font-normal text-slate-400">(you)</span>}</p><p className="truncate text-xs text-slate-400">{m.email} · last sign-in {dateTime(m.lastLoginUtc)}</p></div>
                      <div className="flex items-center gap-2">{!m.isActive && <Badge tone="red">Inactive</Badge>}
                        {role.kind !== 'fixed' && m.id !== user?.id && <Button size="sm" onClick={() => setMoving(m)}><UserCog className="h-3.5 w-3.5" />Change role</Button>}</div>
                    </li>
                  ))}
                </ul>
              )}
            </Card>

            {role.kind === 'fixed' ? (
              <Card><p className="text-sm text-slate-500">Assistant tailors only use the field mobile app. They can see and update the visits assigned to them, and nothing else, so there is nothing to configure here.</p></Card>
            ) : (
              <>
                {data.modules.map(m => (
                  <Card key={m.name} title={m.name} actions={<span className="text-xs text-slate-400">{m.permissions.filter(p => draft.includes(p.key)).length} of {m.permissions.length} on</span>} pad={false}>
                    <ul className="divide-y divide-slate-100">
                      {m.permissions.map(p => {
                        const on = draft.includes(p.key)
                        const isDefault = role.defaults.includes(p.key)
                        const locked = !editable || p.adminOnly
                        return (
                          <li key={p.key} className={clsx('flex items-start justify-between gap-4 px-5 py-3.5', on !== role.permissions.includes(p.key) && 'bg-amber-50/60')}>
                            <div className="min-w-0">
                              <p className="flex flex-wrap items-center gap-2 text-sm font-medium text-slate-800">{p.name}
                                {p.sensitive && <span className="inline-flex items-center gap-1 rounded bg-rose-50 px-1.5 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-rose-600"><ShieldAlert className="h-3 w-3" />Sensitive</span>}
                                {p.adminOnly && <span className="inline-flex items-center gap-1 rounded bg-slate-100 px-1.5 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-slate-500"><Lock className="h-3 w-3" />Admin only</span>}
                                {editable && !p.adminOnly && on !== isDefault && <span className="text-[10px] font-semibold uppercase tracking-wide text-amber-600">Differs from default</span>}
                              </p>
                              <p className="text-sm text-slate-500">{p.description}</p>
                              {p.needs.length > 0 && <p className="mt-0.5 text-xs text-slate-400">Needs: {p.needs.map(n => byKey[n]?.name).join(', ')}</p>}
                            </div>
                            <Switch on={on} disabled={locked} label={p.name} onChange={v => toggle(p.key, v)} />
                          </li>
                        )
                      })}
                    </ul>
                  </Card>
                ))}

                {editable && (
                  <Card title="Save changes">
                    {dirty ? (
                      <div className="mb-4 flex flex-wrap gap-2 text-xs">
                        {added.map(k => <span key={k} className="rounded-full bg-emerald-50 px-2.5 py-1 font-medium text-emerald-700 ring-1 ring-emerald-200">+ {byKey[k]?.name}</span>)}
                        {removed.map(k => <span key={k} className="rounded-full bg-rose-50 px-2.5 py-1 font-medium text-rose-700 ring-1 ring-rose-200">− {byKey[k]?.name}</span>)}
                      </div>
                    ) : <p className="mb-4 text-sm text-slate-400">Switch permissions on or off above, then say why and save.</p>}
                    <Field label="Reason (recorded in the audit log)"><Textarea rows={2} value={reason} onChange={e => setReason(e.target.value)} placeholder="e.g. Supervisors now review the audit log each week" /></Field>
                    <div className="mt-4 flex flex-wrap items-center justify-between gap-3">
                      {role.isCustomised ? <Button onClick={() => confirm(`Restore ${role.name} to its default permissions?`) && reset.mutate()} loading={reset.isPending}><RotateCcw className="h-4 w-4" />Reset to default</Button> : <span />}
                      <div className="flex gap-2">
                        <Button disabled={!dirty} onClick={() => setDraft(role.permissions)}>Discard</Button>
                        <Button variant="primary" disabled={!dirty || reason.trim().length < 3} loading={save.isPending} onClick={() => save.mutate()}><Check className="h-4 w-4" />Save permissions</Button>
                      </div>
                    </div>
                  </Card>
                )}
              </>
            )}
          </div>
        </div>
      )}
      <ChangeRoleDialog person={moving ? { id: moving.id, fullName: moving.fullName, role: sel } : null} onClose={() => setMoving(null)} />
    </>
  )
}

/** Every permission against every role, read-only: the quickest way to answer "who can do X?". */
function Matrix({ data }: { data: Overview }) {
  const roles = data.roles.filter(r => r.kind !== 'fixed')
  const [q, setQ] = useState('')
  return (
    <Card className="mt-6" pad={false}>
      <div className="flex items-center justify-between gap-4 border-b border-slate-100 px-5 py-3">
        <p className="text-sm text-slate-500">Who can do what. Cells outlined in amber differ from the built-in default.</p>
        <input className="input max-w-xs" placeholder="Find a permission…" value={q} onChange={e => setQ(e.target.value)} />
      </div>
      <div className="overflow-x-auto">
        <table className="min-w-full text-sm">
          <thead><tr className="bg-slate-50 text-left text-xs uppercase tracking-wide text-slate-500">
            <th className="sticky left-0 bg-slate-50 px-5 py-3">Permission</th>
            {roles.map(r => <th key={r.role} className="px-3 py-3 text-center">{r.name}</th>)}
          </tr></thead>
          <tbody>
            {data.modules.map(m => {
              const rows = m.permissions.filter(p => !q || `${p.name} ${p.key}`.toLowerCase().includes(q.toLowerCase()))
              if (!rows.length) return null
              return [
                <tr key={m.name}><td colSpan={roles.length + 1} className="bg-brand-50/60 px-5 py-1.5 text-[11px] font-semibold uppercase tracking-[0.14em] text-brand-700">{m.name}</td></tr>,
                ...rows.map(p => (
                  <tr key={p.key} className="border-t border-slate-100">
                    <td className="sticky left-0 bg-white px-5 py-2.5"><span className="font-medium text-slate-800">{p.name}</span>{p.sensitive && <ShieldAlert className="ml-1.5 inline h-3.5 w-3.5 text-rose-400" />}</td>
                    {roles.map(r => {
                      const on = r.permissions.includes(p.key), diff = on !== r.defaults.includes(p.key)
                      return <td key={r.role} className="px-3 py-2.5 text-center">
                        <span className={clsx('inline-grid h-6 w-6 place-items-center rounded-md', on ? 'bg-emerald-50 text-emerald-600' : 'text-slate-300', diff && 'ring-2 ring-amber-400')} title={humanize(r.role)}>{on ? <Check className="h-4 w-4" /> : '–'}</span>
                      </td>
                    })}
                  </tr>
                )),
              ]
            })}
          </tbody>
        </table>
      </div>
    </Card>
  )
}

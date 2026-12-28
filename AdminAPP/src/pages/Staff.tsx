import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Check, Copy, KeyRound, LogOut, Pencil, Plus, UserCog, Wand2 } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { dateTime, humanize } from '../lib/format'
import type { StaffT } from '../lib/types'
import ChangeRoleDialog, { ASSIGNABLE_ROLES } from '../components/ChangeRoleDialog'
import { useAuth } from '../lib/auth'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select } from '../components/ui'

const ROLES = ['Admin', 'OrderManager', 'Supervisor', 'AssistantTailor', 'InventoryStaff', 'ProductionTailor', 'QualityChecker', 'DeliveryAgent']

/** At least 10 characters with a letter and a digit (enforced again on the server). */
const strong = (p: string) => p.length >= 10 && /[A-Za-z]/.test(p) && /\d/.test(p)

/** Cryptographically random, no look-alike characters (0/O, 1/l/I). */
function generatePassword(len = 14) {
  const letters = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ', digits = '23456789', symbols = '-_#@'
  const all = letters + digits + symbols
  const pick = (set: string) => set[crypto.getRandomValues(new Uint32Array(1))[0] % set.length]
  const chars = [pick(letters), pick(digits), ...Array.from({ length: len - 2 }, () => pick(all))]
  for (let i = chars.length - 1; i > 0; i--) { const j = crypto.getRandomValues(new Uint32Array(1))[0] % (i + 1); [chars[i], chars[j]] = [chars[j], chars[i]] }
  return chars.join('')
}

function Secret({ value }: { value: string }) {
  const [copied, setCopied] = useState(false)
  return (
    <div className="flex items-center gap-2 rounded-lg bg-slate-900 px-4 py-3">
      <code className="flex-1 select-all break-all font-mono text-base tracking-wide text-emerald-300">{value}</code>
      <button type="button" onClick={() => navigator.clipboard.writeText(value).then(() => { setCopied(true); setTimeout(() => setCopied(false), 1500) })} className="rounded-md p-1.5 text-slate-300 hover:bg-white/10" aria-label="Copy password">{copied ? <Check className="h-4 w-4" /> : <Copy className="h-4 w-4" />}</button>
    </div>
  )
}

export default function Staff() {
  const { has, user } = useAuth()
  const [moving, setMoving] = useState<StaffT | null>(null)
  const { data, isLoading } = useQuery({ queryKey: ['staff'], queryFn: () => get<StaffT[]>('/admin/staff') })
  const [edit, setEdit] = useState<StaffT | 'new' | null>(null)
  const [reset, setReset] = useState<{ staff: StaffT; password: string; done: boolean } | null>(null)
  const blank = { fullName: '', email: '', phone: '', password: '', role: 'AssistantTailor', serviceArea: '', isActive: true }
  const [f, setF] = useState(blank)
  const open = (s: StaffT | 'new') => { setEdit(s); setF(s === 'new' ? { ...blank, password: generatePassword() } : { fullName: s.fullName, email: s.email, phone: s.phone, password: '', role: s.role, serviceArea: s.serviceArea ?? '', isActive: s.isActive }) }
  const set = (k: string, v: unknown) => setF(s => ({ ...s, [k]: v }))
  const save = useAction(() => edit === 'new'
    ? post('/admin/staff', { fullName: f.fullName, email: f.email, phone: f.phone, password: f.password, role: f.role, serviceArea: f.serviceArea || null })
    : put(`/admin/staff/${(edit as StaffT).id}`, { fullName: f.fullName, phone: f.phone, isActive: f.isActive, serviceArea: f.serviceArea || null }),
    { success: 'Saved', invalidate: [['staff'], ['audit']], onDone: () => setEdit(null) })
  const doReset = useAction(() => post(`/admin/staff/${reset!.staff.id}/reset-password`, { newPassword: reset!.password }), { invalidate: [['audit']], onDone: () => setReset(r => r && { ...r, done: true }) })
  const signOut = useAction((s: StaffT) => post(`/admin/staff/${s.id}/sign-out`), { success: 'Signed out of all devices', invalidate: [['audit']] })

  return (
    <>
      <PageHeader title="Staff" subtitle="Back-office and field team accounts. Account changes, password resets and sign-outs are all recorded in the audit log." actions={<Button variant="primary" onClick={() => open('new')}><Plus className="h-4 w-4" />Add staff</Button>} />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : <DataTable rows={data} rowKey={s => s.id} columns={[
          { header: 'Name', cell: s => <div><p className="font-medium">{s.fullName}</p><p className="text-xs text-slate-400">{s.email}</p></div> },
          { header: 'Role', cell: s => <Badge tone="blue">{humanize(s.role)}</Badge> }, { header: 'Code', cell: s => s.employeeCode },
          { header: 'Area', cell: s => s.serviceArea ?? '—' }, { header: 'Last login', cell: s => dateTime(s.lastLoginUtc), className: 'text-slate-500' },
          { header: 'Status', cell: s => <Badge tone={s.isActive ? 'green' : 'red'}>{s.isActive ? 'Active' : 'Inactive'}</Badge> },
          { header: '', cell: s => (
            <div className="flex justify-end gap-1">
              <Button size="sm" variant="ghost" onClick={() => open(s)}><Pencil className="h-3.5 w-3.5" />Edit</Button>
              {has('roles.manage') && ASSIGNABLE_ROLES.includes(s.role) && s.id !== user?.id && <Button size="sm" variant="ghost" onClick={() => setMoving(s)}><UserCog className="h-3.5 w-3.5" />Change role</Button>}
              <Button size="sm" variant="ghost" onClick={() => setReset({ staff: s, password: generatePassword(), done: false })}><KeyRound className="h-3.5 w-3.5" />Reset password</Button>
              <Button size="sm" variant="ghost" loading={signOut.isPending && signOut.variables?.id === s.id} onClick={() => confirm(`Sign ${s.fullName} out of every device?`) && signOut.mutate(s)}><LogOut className="h-3.5 w-3.5" />Sign out</Button>
            </div>) },
        ]} />}
      </Card>

      <ChangeRoleDialog person={moving} onClose={() => setMoving(null)} />
      <Modal open={!!edit} title={edit === 'new' ? 'Add staff member' : 'Edit staff member'} onClose={() => setEdit(null)} footer={<><Button onClick={() => setEdit(null)}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.fullName || (edit === 'new' && (!f.email || !strong(f.password)))} onClick={() => save.mutate()}>Save</Button></>}>
        <div className="grid grid-cols-2 gap-3">
          <div className="col-span-2"><Field label="Full name"><Input value={f.fullName} onChange={e => set('fullName', e.target.value)} /></Field></div>
          <Field label="Email"><Input type="email" disabled={edit !== 'new'} value={f.email} onChange={e => set('email', e.target.value)} /></Field>
          <Field label="Phone"><Input value={f.phone} onChange={e => set('phone', e.target.value)} /></Field>
          <Field label="Role"><Select disabled={edit !== 'new'} value={f.role} onChange={e => set('role', e.target.value)}>{ROLES.map(r => <option key={r} value={r}>{humanize(r)}</option>)}</Select></Field>
          <Field label="Service area"><Input value={f.serviceArea} onChange={e => set('serviceArea', e.target.value)} /></Field>
          {edit === 'new' && (
            <div className="col-span-2">
              <Field label="Temporary password" hint="Share it securely. At least 10 characters with letters and numbers.">
                <div className="flex gap-2"><Input className="font-mono" value={f.password} onChange={e => set('password', e.target.value)} autoComplete="off" /><Button type="button" onClick={() => set('password', generatePassword())}><Wand2 className="h-4 w-4" />Generate</Button></div>
              </Field>
            </div>
          )}
        </div>
        {edit !== 'new' && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => set('isActive', e.target.checked)} />Account active</label>}
      </Modal>

      <Modal open={!!reset} title={`Reset password — ${reset?.staff.fullName}`} onClose={() => setReset(null)}
        footer={reset?.done ? <Button variant="primary" onClick={() => setReset(null)}>Done</Button> : <><Button onClick={() => setReset(null)}>Cancel</Button><Button variant="primary" loading={doReset.isPending} disabled={!reset || !strong(reset.password)} onClick={() => doReset.mutate()}>Reset password</Button></>}>
        {reset?.done ? (
          <>
            <p className="text-sm text-slate-600">The password was changed and <b>{reset.staff.fullName}</b> was signed out of every device. Give them this temporary password now — <b>it will not be shown again</b>.</p>
            <Secret value={reset.password} />
          </>
        ) : (
          <>
            <p className="text-sm text-slate-600">This signs the person out of every device immediately. The reset is recorded in the audit log.</p>
            <Field label="New temporary password"><div className="flex gap-2"><Input className="font-mono" value={reset?.password ?? ''} onChange={e => setReset(r => r && { ...r, password: e.target.value })} autoComplete="off" /><Button type="button" onClick={() => setReset(r => r && { ...r, password: generatePassword() })}><Wand2 className="h-4 w-4" />Generate</Button></div></Field>
            {reset && !strong(reset.password) && <p className="text-xs text-rose-600">Use at least 10 characters with letters and numbers.</p>}
          </>
        )}
      </Modal>
    </>
  )
}

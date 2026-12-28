import { useEffect, useState } from 'react'
import { put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { humanize } from '../lib/format'
import { Button, Field, Modal, Select, Textarea } from './ui'

export const ASSIGNABLE_ROLES = ['Admin', 'OrderManager', 'Supervisor', 'InventoryStaff', 'ProductionTailor', 'QualityChecker']

/** Moves a staff member to another back-office role. Ends their sessions, so they sign in again with the new access. */
export default function ChangeRoleDialog({ person, onClose }: { person: { id: string; fullName: string; role: string } | null; onClose: () => void }) {
  const [role, setRole] = useState('')
  const [reason, setReason] = useState('')
  useEffect(() => { if (person) { setRole(ASSIGNABLE_ROLES.find(r => r !== person.role) ?? ''); setReason('') } }, [person])
  const save = useAction(() => put(`/admin/access/staff/${person!.id}/role`, { role, reason }), {
    success: 'Role changed. They will need to sign in again.', invalidate: [['access'], ['staff'], ['audit']], onDone: onClose,
  })
  const toAdmin = role === 'Admin', fromAdmin = person?.role === 'Admin'
  return (
    <Modal open={!!person} title={`Change role — ${person?.fullName ?? ''}`} onClose={onClose}
      footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!role || reason.trim().length < 3} onClick={() => save.mutate()}>Change role</Button></>}>
      <div className="space-y-4">
        <p className="text-sm text-slate-500">Currently <b>{humanize(person?.role ?? '')}</b>. They are signed out of every device and their access changes straight away.</p>
        <Field label="New role">
          <Select value={role} onChange={e => setRole(e.target.value)}>{ASSIGNABLE_ROLES.filter(r => r !== person?.role).map(r => <option key={r} value={r}>{humanize(r)}</option>)}</Select>
        </Field>
        {toAdmin && <p className="rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-800 ring-1 ring-amber-200">Admins can see and change everything, including staff accounts, roles, settings and the audit log.</p>}
        {fromAdmin && <p className="rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-800 ring-1 ring-amber-200">You can only demote an admin while at least one other active admin remains.</p>}
        <Field label="Reason (recorded in the audit log)"><Textarea rows={2} value={reason} onChange={e => setReason(e.target.value)} placeholder="e.g. Moved to the stores team" /></Field>
      </div>
    </Modal>
  )
}

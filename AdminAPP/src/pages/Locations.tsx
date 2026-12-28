import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select, Tabs } from '../components/ui'

export interface Loc { id: string; parentId: string | null; name: string; code: string | null; sortOrder: number; isActive: boolean; children: number }
type Kind = 'countries' | 'states' | 'districts' | 'cities'

const KINDS: { id: Kind; label: string; one: string; parent?: Kind; parentLabel?: string; childLabel: string }[] = [
  { id: 'countries', label: 'Countries', one: 'country', childLabel: 'States' },
  { id: 'states', label: 'States', one: 'state', parent: 'countries', parentLabel: 'Country', childLabel: 'Districts' },
  { id: 'districts', label: 'Districts', one: 'district', parent: 'states', parentLabel: 'State', childLabel: 'Cities' },
  { id: 'cities', label: 'Cities', one: 'city', parent: 'districts', parentLabel: 'District', childLabel: 'Service areas' },
]

export const useLocations = (kind: Kind, parentId?: string | null, enabled = true) =>
  useQuery({ queryKey: ['loc', kind, parentId ?? 'all'], queryFn: () => get<Loc[]>(`/admin/locations/${kind}${parentId ? `?parentId=${parentId}` : ''}`), enabled })

export default function Locations() {
  const [kind, setKind] = useState<Kind>('countries')
  return (
    <>
      <PageHeader title="Locations" subtitle="Country, state, district and city masters. Service areas pick from these." />
      <Tabs value={kind} onChange={setKind} tabs={KINDS.map(k => ({ id: k.id, label: k.label }))} />
      <KindTable key={kind} kind={kind} />
    </>
  )
}

function KindTable({ kind }: { kind: Kind }) {
  const meta = KINDS.find(k => k.id === kind)!
  const { data, isLoading } = useLocations(kind)
  const parents = useLocations(meta.parent ?? 'countries', null, !!meta.parent)
  const [edit, setEdit] = useState<Loc | 'new' | null>(null)
  const [filter, setFilter] = useState('')
  const parentName = (id: string | null) => parents.data?.find(p => p.id === id)?.name ?? ''
  const rows = (data ?? []).filter(r => !filter || r.parentId === filter)
  return (
    <div className="mt-4">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        {meta.parent ? (
          <Select className="max-w-xs" value={filter} onChange={e => setFilter(e.target.value)}>
            <option value="">All {meta.parentLabel!.toLowerCase()}s</option>
            {parents.data?.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
          </Select>
        ) : <span />}
        <Button variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New {meta.one}</Button>
      </div>
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : <DataTable rows={rows} rowKey={r => r.id} columns={[
          { header: meta.one[0].toUpperCase() + meta.one.slice(1), cell: r => <span className="font-medium">{r.name}</span> },
          ...(meta.parent ? [{ header: meta.parentLabel!, cell: (r: Loc) => parentName(r.parentId) }] : []),
          ...(kind === 'countries' || kind === 'states' ? [{ header: 'Code', cell: (r: Loc) => r.code ?? '' }] : []),
          { header: meta.childLabel, cell: r => r.children },
          { header: 'Status', cell: r => <Badge tone={r.isActive ? 'green' : 'slate'}>{r.isActive ? 'Active' : 'Inactive'}</Badge> },
          { header: '', cell: r => <Button size="sm" variant="ghost" onClick={() => setEdit(r)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
        ]} />}
      </Card>
      {edit && <Form kind={kind} row={edit === 'new' ? null : edit} defaultParent={filter} onClose={() => setEdit(null)} />}
    </div>
  )
}

function Form({ kind, row, defaultParent, onClose }: { kind: Kind; row: Loc | null; defaultParent: string; onClose: () => void }) {
  const meta = KINDS.find(k => k.id === kind)!
  const parents = useLocations(meta.parent ?? 'countries', null, !!meta.parent)
  const [f, setF] = useState({ parentId: row?.parentId ?? (defaultParent || ''), name: row?.name ?? '', code: row?.code ?? '', sortOrder: row?.sortOrder ?? 0, isActive: row?.isActive ?? true })
  const save = useAction(() => {
    const body = { ...f, parentId: f.parentId || null, code: f.code || null }
    return row ? put(`/admin/locations/${kind}/${row.id}`, body) : post(`/admin/locations/${kind}`, body)
  }, { success: 'Saved', invalidate: [['loc']], onDone: onClose })
  return (
    <Modal open title={`${row ? 'Edit' : 'New'} ${meta.one}`} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.name.trim() || (!!meta.parent && !f.parentId)} onClick={() => save.mutate()}>Save</Button></>}>
      {meta.parent && <Field label={meta.parentLabel!}><Select value={f.parentId} onChange={e => setF({ ...f, parentId: e.target.value })}><option value="">Select…</option>{parents.data?.filter(p => p.isActive || p.id === f.parentId).map(p => <option key={p.id} value={p.id}>{p.name}</option>)}</Select></Field>}
      <Field label="Name"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
      <div className="grid grid-cols-2 gap-3">
        {(kind === 'countries' || kind === 'states') && <Field label="Code (optional)"><Input value={f.code} maxLength={10} onChange={e => setF({ ...f, code: e.target.value })} /></Field>}
        <Field label="Display order"><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
      </div>
      <label className="mt-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => setF({ ...f, isActive: e.target.checked })} />Active</label>
    </Modal>
  )
}

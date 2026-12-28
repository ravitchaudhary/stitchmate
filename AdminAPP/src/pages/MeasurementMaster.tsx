import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { ImageField } from '../components/Photo'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select, Textarea } from '../components/ui'

interface M { id: string; code: string; label: string; description: string | null; defaultUnit: string; precision: number; minValue: number; maxValue: number; helpText: string | null; guideImageId: string | null; isActive: boolean }
const blank = { code: '', label: '', description: '', defaultUnit: 'in', precision: 1, minValue: 10, maxValue: 60, helpText: '', guideImageId: null as string | null, isActive: true }

export default function MeasurementMaster() {
  const { has } = useAuth()
  const { data, isLoading } = useQuery({ queryKey: ['masters'], queryFn: () => get<M[]>('/admin/catalog/measurement-master') })
  const [edit, setEdit] = useState<M | 'new' | null>(null)
  const [f, setF] = useState(blank)
  const open = (m: M | 'new') => { setEdit(m); setF(m === 'new' ? blank : { ...blank, ...m, description: m.description ?? '', helpText: m.helpText ?? '', guideImageId: m.guideImageId }) }
  const save = useAction(() => edit === 'new' ? post('/admin/catalog/measurement-master', f) : put(`/admin/catalog/measurement-master/${(edit as M).id}`, f), { success: 'Saved', invalidate: [['masters']], onDone: () => setEdit(null) })
  const set = (k: string, v: unknown) => setF(s => ({ ...s, [k]: v }))
  return (
    <>
      <PageHeader title="Measurement master" subtitle="Body measurement fields, valid ranges and the guidance shown to customers and tailors." actions={has('catalog.manage') && <Button variant="primary" onClick={() => open('new')}><Plus className="h-4 w-4" />New measurement</Button>} />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : <DataTable rows={data} rowKey={m => m.id} columns={[
          { header: 'Code', cell: m => <code className="rounded bg-slate-100 px-1.5 py-0.5 text-xs">{m.code}</code> },
          { header: 'Label', cell: m => <span className="font-medium">{m.label}</span> },
          { header: 'Range', cell: m => `${m.minValue} – ${m.maxValue} ${m.defaultUnit}` },
          { header: 'Guidance', cell: m => <span className="line-clamp-1 text-slate-500">{m.helpText ?? '—'}</span> },
          { header: 'Status', cell: m => <Badge tone={m.isActive ? 'green' : 'slate'}>{m.isActive ? 'Active' : 'Inactive'}</Badge> },
          { header: '', cell: m => has('catalog.manage') && <Button size="sm" variant="ghost" onClick={() => open(m)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
        ]} />}
      </Card>
      <Modal open={!!edit} title={edit === 'new' ? 'New measurement' : 'Edit measurement'} onClose={() => setEdit(null)} footer={<><Button onClick={() => setEdit(null)}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.code || !f.label} onClick={() => save.mutate()}>Save</Button></>}>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Code"><Input value={f.code} onChange={e => set('code', e.target.value.toLowerCase().replace(/\s+/g, '_'))} disabled={edit !== 'new'} /></Field>
          <Field label="Label"><Input value={f.label} onChange={e => set('label', e.target.value)} /></Field>
          <Field label="Unit"><Select value={f.defaultUnit} onChange={e => set('defaultUnit', e.target.value)}><option value="in">Inches</option><option value="cm">Centimetres</option></Select></Field>
          <Field label="Precision (decimals)"><Input type="number" min={0} max={3} value={f.precision} onChange={e => set('precision', Number(e.target.value))} /></Field>
          <Field label="Minimum"><Input type="number" value={f.minValue} onChange={e => set('minValue', Number(e.target.value))} /></Field>
          <Field label="Maximum"><Input type="number" value={f.maxValue} onChange={e => set('maxValue', Number(e.target.value))} /></Field>
        </div>
        <Field label="Help text"><Textarea value={f.helpText} onChange={e => set('helpText', e.target.value)} /></Field>
        <Field label="Guide image (shown to customers and tailors)"><ImageField value={f.guideImageId} onChange={id => set('guideImageId', id)} /></Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => set('isActive', e.target.checked)} />Active</label>
      </Modal>
    </>
  )
}

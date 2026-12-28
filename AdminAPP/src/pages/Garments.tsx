import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Settings2, Clock } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { money } from '../lib/format'
import type { GarmentT } from '../lib/types'
import { ImageField, Photo } from '../components/Photo'
import { Badge, Button, Card, Empty, Field, Input, Loading, Modal, PageHeader, Select, Tabs, Textarea } from '../components/ui'

interface Category { id: string; name: string; gender: string; isActive: boolean }
interface SubCat { id: string; categoryId: string; name: string; isActive: boolean }
interface Master { id: string; code: string; label: string; defaultUnit: string }
interface Detail { garment: GarmentT; measurements: { measurementMasterId: string; isRequired: boolean; sortOrder: number }[]; designOptions: { id: string; group: string; name: string; imageId: string | null; priceSurcharge: number }[] }

export default function Garments() {
  const { has } = useAuth()
  const { data, isLoading } = useQuery({ queryKey: ['garments'], queryFn: () => get<GarmentT[]>('/admin/catalog/garments') })
  const [editing, setEditing] = useState<GarmentT | 'new' | null>(null)
  if (isLoading || !data) return <Loading />
  const groups = Object.entries(data.reduce<Record<string, GarmentT[]>>((a, g) => ((a[g.categoryName] ??= []).push(g), a), {}))

  return (
    <>
      <PageHeader title="Garments" subtitle="Garment catalogue, required measurements and design options." actions={has('catalog.manage') && <Button variant="primary" onClick={() => setEditing('new')}><Plus className="h-4 w-4" />New garment</Button>} />
      {groups.length === 0 && <Card><Empty title="No garments yet" /></Card>}
      {groups.map(([cat, items]) => (
        <section key={cat} className="mb-8">
          <h2 className="mb-3 font-display text-lg font-semibold text-brand-800">{cat}</h2>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
            {items.map(g => (
              <div key={g.id} className="card fade-in group flex flex-col p-5 transition hover:shadow-pop">
                <div className="flex items-start justify-between">
                  {g.imageId ? <Photo id={g.imageId} size={48} className="!rounded-xl" zoom={false} /> : <div className="grid h-12 w-12 place-items-center rounded-xl bg-gradient-to-br from-brand-50 to-brand-100 font-display text-lg font-semibold text-brand-700">{g.name[0]}</div>}
                  <Badge>{g.code}</Badge>
                </div>
                <h3 className="mt-3 font-semibold text-slate-900">{g.name}</h3>
                {g.subCategoryName && <p className="text-xs font-medium text-brand-600">{g.subCategoryName}</p>}
                <p className="mt-1 line-clamp-2 flex-1 text-sm text-slate-500">{g.description}</p>
                <div className="mt-4 flex items-center justify-between border-t border-slate-100 pt-3 text-sm">
                  <span className="font-semibold text-brand-800">{money(g.baseStitchingPrice)}</span>
                  <span className="flex items-center gap-1 text-slate-400"><Clock className="h-3.5 w-3.5" />{g.estimatedDays} days</span>
                  {has('catalog.manage') && <Button size="sm" onClick={() => setEditing(g)}><Settings2 className="h-3.5 w-3.5" />Configure</Button>}
                </div>
              </div>
            ))}
          </div>
        </section>
      ))}
      {editing && <Editor garment={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  )
}

function Editor({ garment, onClose }: { garment: GarmentT | null; onClose: () => void }) {
  const [tab, setTab] = useState<'details' | 'measurements' | 'design'>('details')
  const [id, setId] = useState(garment?.id)
  return (
    <Modal open wide title={garment ? `Configure ${garment.name}` : 'New garment'} onClose={onClose}>
      <Tabs value={tab} onChange={setTab} tabs={[{ id: 'details', label: 'Details' }, { id: 'measurements', label: 'Measurements' }, { id: 'design', label: 'Design options' }]} />
      {tab === 'details' && <Details garment={garment} onSaved={gid => { setId(gid); if (!garment) setTab('measurements') }} />}
      {tab !== 'details' && !id && <p className="py-8 text-center text-sm text-slate-500">Save the garment details first.</p>}
      {tab === 'measurements' && id && <Mapping garmentId={id} />}
      {tab === 'design' && id && <Designs garmentId={id} />}
    </Modal>
  )
}

function Details({ garment, onSaved }: { garment: GarmentT | null; onSaved: (id: string) => void }) {
  const { data: cats } = useQuery({ queryKey: ['categories'], queryFn: () => get<Category[]>('/admin/catalog/categories') })
  const { data: subs } = useQuery({ queryKey: ['subcategories'], queryFn: () => get<SubCat[]>('/admin/catalog/subcategories') })
  const [f, setF] = useState({ categoryId: garment?.categoryId ?? '', subCategoryId: garment?.subCategoryId ?? '' as string | null, code: garment?.code ?? '', name: garment?.name ?? '', description: garment?.description ?? '', baseStitchingPrice: garment?.baseStitchingPrice ?? 0, estimatedDays: garment?.estimatedDays ?? 7, imageId: garment?.imageId ?? null as string | null, isActive: true })
  const save = useAction(() => garment ? put<{ id: string }>(`/admin/catalog/garments/${garment.id}`, f) : post<{ id: string }>('/admin/catalog/garments', f), { success: 'Garment saved', invalidate: [['garments']], onDone: r => onSaved(r.id) })
  const set = (k: string, v: unknown) => setF(s => ({ ...s, [k]: v }))
  return (
    <div className="space-y-4">
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Category"><Select value={f.categoryId} onChange={e => setF(s => ({ ...s, categoryId: e.target.value, subCategoryId: null }))}><option value="">Select…</option>{cats?.filter(c => c.isActive || c.id === f.categoryId).map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
        <Field label="Sub-category" hint="Optional. Create them under Categories."><Select value={f.subCategoryId ?? ''} onChange={e => set('subCategoryId', e.target.value || null)}><option value="">None</option>{subs?.filter(s => s.categoryId === f.categoryId && (s.isActive || s.id === f.subCategoryId)).map(s => <option key={s.id} value={s.id}>{s.name}</option>)}</Select></Field>
        <Field label="Code"><Input value={f.code} onChange={e => set('code', e.target.value.toUpperCase())} placeholder="M-SHIRT" /></Field>
        <Field label="Name"><Input value={f.name} onChange={e => set('name', e.target.value)} /></Field>
        <Field label="Base stitching price (₹)"><Input type="number" min={0} value={f.baseStitchingPrice} onChange={e => set('baseStitchingPrice', Number(e.target.value))} /></Field>
        <Field label="Estimated days"><Input type="number" min={1} value={f.estimatedDays} onChange={e => set('estimatedDays', Number(e.target.value))} /></Field>
      </div>
      <Field label="Description"><Textarea value={f.description} onChange={e => set('description', e.target.value)} /></Field>
      <Field label="Garment image" hint="Shown to customers in the app. JPEG or PNG; it is resized automatically."><ImageField value={f.imageId} onChange={id => set('imageId', id)} /></Field>
      <div className="flex justify-end"><Button variant="primary" disabled={!f.categoryId || !f.code || !f.name} loading={save.isPending} onClick={() => save.mutate()}>Save details</Button></div>
    </div>
  )
}

function Mapping({ garmentId }: { garmentId: string }) {
  const { data: masters } = useQuery({ queryKey: ['masters'], queryFn: () => get<Master[]>('/admin/catalog/measurement-master') })
  const { data: detail } = useQuery({ queryKey: ['garment', garmentId], queryFn: () => get<Detail>(`/admin/catalog/garments/${garmentId}`) })
  const [sel, setSel] = useState<Record<string, { on: boolean; required: boolean }> | null>(null)
  if (!masters || !detail) return <Loading />
  const state = sel ?? Object.fromEntries(masters.map(m => { const x = detail.measurements.find(d => d.measurementMasterId === m.id); return [m.id, { on: !!x, required: x?.isRequired ?? true }] }))
  const order = detail.measurements.map(m => m.measurementMasterId)
  return <MappingForm masters={masters} state={state} setSel={setSel} order={order} garmentId={garmentId} />
}

function MappingForm({ masters, state, setSel, order, garmentId }: { masters: Master[]; state: Record<string, { on: boolean; required: boolean }>; setSel: (s: Record<string, { on: boolean; required: boolean }>) => void; order: string[]; garmentId: string }) {
  const save = useAction(() => {
    const ids = [...order.filter(i => state[i]?.on), ...masters.filter(m => state[m.id].on && !order.includes(m.id)).map(m => m.id)]
    return put(`/admin/catalog/garments/${garmentId}/measurements`, ids.map((mid, i) => ({ measurementMasterId: mid, isRequired: state[mid].required, sortOrder: i + 1 })))
  }, { success: 'Measurements saved', invalidate: [['garment', garmentId]] })
  return (
    <div className="space-y-3">
      <p className="text-sm text-slate-500">Choose which measurements customers must provide for this garment.</p>
      <div className="grid gap-2 sm:grid-cols-2">
        {masters.map(m => (
          <div key={m.id} className="flex items-center justify-between rounded-lg border border-slate-200 px-3 py-2.5 text-sm">
            <label className="flex items-center gap-2"><input type="checkbox" checked={state[m.id].on} onChange={e => setSel({ ...state, [m.id]: { ...state[m.id], on: e.target.checked } })} />{m.label}</label>
            <label className="flex items-center gap-1.5 text-xs text-slate-500"><input type="checkbox" disabled={!state[m.id].on} checked={state[m.id].required} onChange={e => setSel({ ...state, [m.id]: { ...state[m.id], required: e.target.checked } })} />Required</label>
          </div>
        ))}
      </div>
      <div className="flex justify-end"><Button variant="primary" loading={save.isPending} onClick={() => save.mutate()}>Save mapping</Button></div>
    </div>
  )
}

function Designs({ garmentId }: { garmentId: string }) {
  const { data } = useQuery({ queryKey: ['garment', garmentId], queryFn: () => get<Detail>(`/admin/catalog/garments/${garmentId}`) })
  const [f, setF] = useState({ group: 'Style', name: '', priceSurcharge: 0, fabricAdjustment: 0, imageId: null as string | null })
  const add = useAction(() => post(`/admin/catalog/garments/${garmentId}/design-options`, { ...f, isActive: true }), { success: 'Option added', invalidate: [['garment', garmentId]], onDone: () => setF({ ...f, name: '', imageId: null }) })
  if (!data) return <Loading />
  return (
    <div className="space-y-4">
      {data.designOptions.length ? (
        <ul className="divide-y divide-slate-100 rounded-lg border border-slate-200">
          {data.designOptions.map(d => <li key={d.id} className="flex items-center justify-between px-4 py-2.5 text-sm"><span className="flex items-center gap-3">{d.imageId && <Photo id={d.imageId} size={36} />}<Badge>{d.group}</Badge> <span className="font-medium">{d.name}</span></span><span className="text-slate-500">+{money(d.priceSurcharge)}</span></li>)}
        </ul>
      ) : <p className="text-sm text-slate-500">No design options yet.</p>}
      <div className="grid items-end gap-3 sm:grid-cols-5">
        <Field label="Group"><Input value={f.group} onChange={e => setF({ ...f, group: e.target.value })} /></Field>
        <div className="sm:col-span-2"><Field label="Name"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field></div>
        <Field label="Surcharge ₹"><Input type="number" min={0} value={f.priceSurcharge} onChange={e => setF({ ...f, priceSurcharge: Number(e.target.value) })} /></Field>
        <Field label="Fabric ± m"><Input type="number" step="0.05" value={f.fabricAdjustment} onChange={e => setF({ ...f, fabricAdjustment: Number(e.target.value) })} /></Field>
      </div>
      <Field label="Image (optional)"><ImageField value={f.imageId} onChange={id => setF({ ...f, imageId: id })} size={72} /></Field>
      <div className="flex justify-end"><Button variant="primary" disabled={!f.name} loading={add.isPending} onClick={() => add.mutate()}><Plus className="h-4 w-4" />Add option</Button></div>
    </div>
  )
}

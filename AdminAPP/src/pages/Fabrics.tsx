import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, PackagePlus, History, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { dateTime, humanize, money } from '../lib/format'
import { ImageField, Photo } from '../components/Photo'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select, Tabs, Textarea } from '../components/ui'
import { BrandsTab, CategoriesTab, useBrands, useFabricCategories } from '../components/FabricMasters'

interface Fabric { imageId: string | null; id: string; fabricTypeId: string; fabricType?: { name: string }; sku: string; name: string; color: string | null; pattern: string | null; widthInches: number; pricePerMeter: number; stockMeters: number; reservedMeters: number; reorderLevel: number; isActive: boolean; brandId: string | null; brand?: { name: string } | null; categories?: { fabricCategoryId: string }[] }
interface FType { id: string; name: string }
interface Tx { id: string; type: string; quantityMeters: number; note: string | null; createdAtUtc: string }

export default function Fabrics() {
  const { has } = useAuth()
  const invent = has('fabric.manage')
  const { data, isLoading } = useQuery({ queryKey: ['stock'], queryFn: () => get<Fabric[]>('/admin/fabric/stock') })
  const [edit, setEdit] = useState<Fabric | 'new' | null>(null)
  const [adj, setAdj] = useState<Fabric | null>(null)
  const [hist, setHist] = useState<Fabric | null>(null)
  const [tab, setTab] = useState<'fabrics' | 'brands' | 'categories'>('fabrics')
  const [q, setQ] = useState('')
  const [brandId, setBrandId] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const brands = useBrands(), categories = useFabricCategories()
  const catName = (id: string) => categories.data?.find(c => c.id === id)?.name
  const rows = (data ?? []).filter(x =>
    (!q || `${x.name} ${x.sku} ${x.color ?? ''} ${x.brand?.name ?? ''}`.toLowerCase().includes(q.toLowerCase())) &&
    (!brandId || x.brandId === brandId) && (!categoryId || x.categories?.some(c => c.fabricCategoryId === categoryId)))
  return (
    <>
      <PageHeader title="Fabrics & stock" subtitle="Brands, categories, the fabrics you sell, live availability and every stock movement." actions={invent && tab === 'fabrics' && <Button variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New fabric</Button>} />
      <Tabs tabs={[{ id: 'fabrics', label: 'Fabrics', count: data?.length }, { id: 'brands', label: 'Brands', count: brands.data?.length }, { id: 'categories', label: 'Categories', count: categories.data?.length }]} value={tab} onChange={setTab} />
      {tab === 'brands' && <BrandsTab canManage={invent} />}
      {tab === 'categories' && <CategoriesTab canManage={invent} />}
      {tab === 'fabrics' && <Card pad={false}>
        <div className="flex flex-wrap gap-3 border-b border-slate-100 p-4">
          <Input className="max-w-xs" placeholder="Search name, SKU, colour or brand…" value={q} onChange={e => setQ(e.target.value)} />
          <Select className="!w-48" value={categoryId} onChange={e => setCategoryId(e.target.value)} aria-label="Category"><option value="">All categories</option>{categories.data?.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</Select>
          <Select className="!w-48" value={brandId} onChange={e => setBrandId(e.target.value)} aria-label="Brand"><option value="">All brands</option>{brands.data?.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}</Select>
        </div>
        {isLoading || !data ? <Loading /> : <DataTable rows={rows} rowKey={f => f.id} columns={[
          { header: 'Fabric', cell: f => <div className="flex items-center gap-3">{f.imageId ? <Photo id={f.imageId} size={40} /> : <span className="h-10 w-10 shrink-0 rounded-lg bg-brand-50" />}<div><p className="font-medium">{f.name}</p><p className="text-xs text-slate-400">{f.sku} · {f.fabricType?.name} · {f.widthInches}″ wide</p></div></div> },
          { header: 'Brand', cell: f => f.brand?.name ?? <span className="text-slate-300">—</span> },
          { header: 'Categories', cell: f => f.categories?.length ? <div className="flex flex-wrap gap-1">{f.categories.map(c => <Badge key={c.fabricCategoryId} tone="blue">{catName(c.fabricCategoryId) ?? '…'}</Badge>)}</div> : <Badge tone="amber">None</Badge> },
          { header: 'Price / m', cell: f => money(f.pricePerMeter) },
          { header: 'In stock', cell: f => `${f.stockMeters} m` },
          { header: 'Reserved', cell: f => `${f.reservedMeters} m` },
          { header: 'Available', cell: f => { const a = f.stockMeters - f.reservedMeters; return <Badge tone={a <= f.reorderLevel ? 'red' : 'green'}>{a} m</Badge> } },
          { header: '', cell: f => invent && (
            <div className="flex justify-end gap-1">
              <Button size="sm" variant="ghost" onClick={() => setAdj(f)}><PackagePlus className="h-3.5 w-3.5" />Stock</Button>
              <Button size="sm" variant="ghost" onClick={() => setHist(f)}><History className="h-3.5 w-3.5" />History</Button>
              <Button size="sm" variant="ghost" onClick={() => setEdit(f)}><Pencil className="h-3.5 w-3.5" />Edit</Button>
            </div>) },
        ]} />}
      </Card>}
      {edit && <FabricForm fabric={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
      {adj && <AdjustForm fabric={adj} onClose={() => setAdj(null)} />}
      {hist && <HistoryModal fabric={hist} onClose={() => setHist(null)} />}
    </>
  )
}

function FabricForm({ fabric, onClose }: { fabric: Fabric | null; onClose: () => void }) {
  const { data: types } = useQuery({ queryKey: ['ftypes'], queryFn: () => get<FType[]>('/admin/fabric/types') })
  const [f, setF] = useState({ fabricTypeId: fabric?.fabricTypeId ?? '', sku: fabric?.sku ?? '', name: fabric?.name ?? '', color: fabric?.color ?? '', pattern: fabric?.pattern ?? '', widthInches: fabric?.widthInches ?? 44, pricePerMeter: fabric?.pricePerMeter ?? 0, reorderLevel: fabric?.reorderLevel ?? 20, imageId: fabric?.imageId ?? null as string | null, isActive: fabric?.isActive ?? true, brandId: fabric?.brandId ?? '', categoryIds: fabric?.categories?.map(c => c.fabricCategoryId) ?? [] as string[] })
  const brands = useBrands(), categories = useFabricCategories()
  const set = (k: string, v: unknown) => setF(s => ({ ...s, [k]: v }))
  const body = () => ({ ...f, brandId: f.brandId || '00000000-0000-0000-0000-000000000000' })
  const save = useAction(() => fabric ? put(`/admin/fabric/variants/${fabric.id}`, body()) : post('/admin/fabric/variants', body()), { success: 'Fabric saved', invalidate: [['stock'], ['fabric-brands'], ['fabric-categories']], onDone: onClose })
  return (
    <Modal open title={fabric ? 'Edit fabric' : 'New fabric'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.fabricTypeId || !f.sku || !f.name} onClick={() => save.mutate()}>Save</Button></>}>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Type"><Select value={f.fabricTypeId} onChange={e => set('fabricTypeId', e.target.value)}><option value="">Select…</option>{types?.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
        <Field label="SKU"><Input value={f.sku} onChange={e => set('sku', e.target.value.toUpperCase())} /></Field>
        <div className="col-span-2"><Field label="Name"><Input value={f.name} onChange={e => set('name', e.target.value)} /></Field></div>
        <div className="col-span-2"><Field label="Brand"><Select value={f.brandId} onChange={e => set('brandId', e.target.value)}><option value="">No brand</option>{brands.data?.map(b => <option key={b.id} value={b.id}>{b.name}{b.isActive ? '' : ' (hidden)'}</option>)}</Select></Field></div>
        <div className="col-span-2">
          <p className="label">Suitable for</p>
          <div className="flex flex-wrap gap-2">
            {categories.data?.map(c => {
              const on = f.categoryIds.includes(c.id)
              return <button type="button" key={c.id} aria-pressed={on} onClick={() => set('categoryIds', on ? f.categoryIds.filter(x => x !== c.id) : [...f.categoryIds, c.id])} className={`rounded-full border px-3 py-1 text-sm transition ${on ? 'border-brand-600 bg-brand-600 text-white' : 'border-slate-200 text-slate-600 hover:bg-slate-50'}`}>{c.name}</button>
            })}
          </div>
          {f.categoryIds.length === 0 && <p className="mt-1 text-xs text-amber-600">Without a category, customers only find this fabric under “All”.</p>}
        </div>
        <Field label="Colour"><Input value={f.color} onChange={e => set('color', e.target.value)} /></Field>
        <Field label="Pattern"><Input value={f.pattern} onChange={e => set('pattern', e.target.value)} /></Field>
        <Field label="Width (inches)"><Input type="number" value={f.widthInches} onChange={e => set('widthInches', Number(e.target.value))} /></Field>
        <Field label="Price per metre (₹)"><Input type="number" value={f.pricePerMeter} onChange={e => set('pricePerMeter', Number(e.target.value))} /></Field>
        <Field label="Reorder level (m)"><Input type="number" value={f.reorderLevel} onChange={e => set('reorderLevel', Number(e.target.value))} /></Field>
        <div className="col-span-2"><Field label="Swatch image"><ImageField value={f.imageId} onChange={id => set('imageId', id)} size={80} /></Field></div>
      </div>
    </Modal>
  )
}

function AdjustForm({ fabric, onClose }: { fabric: Fabric; onClose: () => void }) {
  const [type, setType] = useState('Receipt')
  const [meters, setMeters] = useState('')
  const [note, setNote] = useState('')
  const save = useAction(() => post(`/admin/fabric/variants/${fabric.id}/stock`, { type, meters: Number(meters), note: note || null }), { success: 'Stock updated', invalidate: [['stock'], ['dashboard']], onDone: onClose })
  return (
    <Modal open title={`Stock — ${fabric.name}`} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!(Number(meters) > 0)} onClick={() => save.mutate()}>Record</Button></>}>
      <p className="text-sm text-slate-500">Currently <b>{fabric.stockMeters} m</b> in stock.</p>
      <Field label="Movement"><Select value={type} onChange={e => setType(e.target.value)}><option value="Receipt">Receipt (add)</option><option value="Return">Return (add)</option><option value="Issue">Issue (remove)</option><option value="Adjustment">Adjustment (set to quantity)</option></Select></Field>
      <Field label="Metres"><Input type="number" min={0} step="0.1" value={meters} onChange={e => setMeters(e.target.value)} /></Field>
      <Field label="Note"><Textarea value={note} onChange={e => setNote(e.target.value)} /></Field>
    </Modal>
  )
}

function HistoryModal({ fabric, onClose }: { fabric: Fabric; onClose: () => void }) {
  const { data } = useQuery({ queryKey: ['stockhist', fabric.id], queryFn: () => get<Tx[]>(`/admin/fabric/variants/${fabric.id}/history`) })
  return (
    <Modal open wide title={`History — ${fabric.name}`} onClose={onClose}>
      {!data ? <Loading /> : <DataTable rows={data} rowKey={t => t.id} columns={[{ header: 'When', cell: t => dateTime(t.createdAtUtc) }, { header: 'Type', cell: t => <Badge>{humanize(t.type)}</Badge> }, { header: 'Metres', cell: t => t.quantityMeters }, { header: 'Note', cell: t => t.note ?? '—' }]} />}
    </Modal>
  )
}

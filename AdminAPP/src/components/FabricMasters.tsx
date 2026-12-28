import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Pencil, Plus } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { ImageField, Photo } from './Photo'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, Textarea } from './ui'

export interface Brand { id: string; name: string; description: string | null; logoImageId: string | null; isActive: boolean; sortOrder: number; fabrics: number }
export interface FabricCategory { id: string; name: string; description: string | null; isActive: boolean; sortOrder: number; fabrics: number; garmentIds: string[] }
interface Garment { id: string; name: string; fabricCategoryId: string | null }

export const useBrands = () => useQuery({ queryKey: ['fabric-brands'], queryFn: () => get<Brand[]>('/admin/fabric/brands') })
export const useFabricCategories = () => useQuery({ queryKey: ['fabric-categories'], queryFn: () => get<FabricCategory[]>('/admin/fabric/categories') })

const status = (on: boolean) => <Badge tone={on ? 'green' : 'slate'}>{on ? 'Active' : 'Hidden'}</Badge>

function Active({ value, onChange, hint }: { value: boolean; onChange: (v: boolean) => void; hint: string }) {
  return (
    <label className="flex items-start gap-3">
      <input type="checkbox" className="mt-1 h-4 w-4" checked={value} onChange={e => onChange(e.target.checked)} />
      <span><span className="block text-sm font-medium text-slate-800">Active</span><span className="text-xs text-slate-500">{hint}</span></span>
    </label>
  )
}

// ---------------------------------------------------------------- brands
export function BrandsTab({ canManage }: { canManage: boolean }) {
  const { data, isLoading } = useBrands()
  const [edit, setEdit] = useState<Brand | 'new' | null>(null)
  return (
    <Card title="Fabric brands" pad={false} actions={canManage && <Button size="sm" variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New brand</Button>}>
      {isLoading || !data ? <Loading /> : (
        <DataTable rows={data} rowKey={b => b.id} empty={<p className="py-10 text-center text-sm text-slate-500">No brands yet. Add the mills and labels you stock.</p>} columns={[
          { header: 'Brand', cell: b => <div className="flex items-center gap-3">{b.logoImageId ? <Photo id={b.logoImageId} size={40} /> : <span className="grid h-10 w-10 shrink-0 place-items-center rounded-lg bg-brand-50 text-sm font-semibold text-brand-700">{b.name[0]}</span>}<div><p className="font-medium">{b.name}</p>{b.description && <p className="text-xs text-slate-400">{b.description}</p>}</div></div> },
          { header: 'Fabrics', cell: b => b.fabrics },
          { header: 'Order', cell: b => b.sortOrder, className: 'text-slate-500' },
          { header: 'Status', cell: b => status(b.isActive) },
          { header: '', cell: b => canManage && <Button size="sm" variant="ghost" onClick={() => setEdit(b)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
        ]} />
      )}
      {edit && <BrandForm brand={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
    </Card>
  )
}

function BrandForm({ brand, onClose }: { brand: Brand | null; onClose: () => void }) {
  const [f, setF] = useState({ name: brand?.name ?? '', description: brand?.description ?? '', logoImageId: brand?.logoImageId ?? null as string | null, isActive: brand?.isActive ?? true, sortOrder: brand?.sortOrder ?? 0 })
  const save = useAction(() => brand ? put(`/admin/fabric/brands/${brand.id}`, f) : post('/admin/fabric/brands', f), { success: 'Brand saved', invalidate: [['fabric-brands'], ['stock']], onDone: onClose })
  return (
    <Modal open title={brand ? 'Edit brand' : 'New brand'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={f.name.trim().length < 2} onClick={() => save.mutate()}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Brand name"><Input value={f.name} maxLength={60} onChange={e => setF({ ...f, name: e.target.value })} autoFocus /></Field>
        <Field label="Description"><Textarea rows={2} value={f.description} maxLength={300} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        <Field label="Display order" hint="Lower numbers are shown first."><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
        <Field label="Logo (optional)"><ImageField value={f.logoImageId} onChange={id => setF(s => ({ ...s, logoImageId: id }))} size={72} /></Field>
        <Active value={f.isActive} onChange={v => setF({ ...f, isActive: v })} hint="Switch off to hide this brand and all its fabrics from the customer app." />
      </div>
    </Modal>
  )
}

// ---------------------------------------------------------------- categories
export function CategoriesTab({ canManage }: { canManage: boolean }) {
  const { data, isLoading } = useFabricCategories()
  const garments = useQuery({ queryKey: ['fabric-garments'], queryFn: () => get<Garment[]>('/admin/fabric/garments') })
  const [edit, setEdit] = useState<FabricCategory | 'new' | null>(null)
  const names = (ids: string[]) => ids.map(id => garments.data?.find(g => g.id === id)?.name).filter(Boolean)
  return (
    <Card title="Fabric categories" pad={false} actions={canManage && <Button size="sm" variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New category</Button>}>
      {isLoading || !data ? <Loading /> : (
        <DataTable rows={data} rowKey={c => c.id} empty={<p className="py-10 text-center text-sm text-slate-500">No categories yet. Add Shirt, Pant, Kurta and so on.</p>} columns={[
          { header: 'Category', cell: c => <div><p className="font-medium">{c.name}</p>{c.description && <p className="text-xs text-slate-400">{c.description}</p>}</div> },
          { header: 'Shown first for', cell: c => names(c.garmentIds).length ? <div className="flex flex-wrap gap-1">{names(c.garmentIds).map(n => <Badge key={n} tone="blue">{n}</Badge>)}</div> : <span className="text-slate-300">—</span> },
          { header: 'Fabrics', cell: c => c.fabrics },
          { header: 'Order', cell: c => c.sortOrder, className: 'text-slate-500' },
          { header: 'Status', cell: c => status(c.isActive) },
          { header: '', cell: c => canManage && <Button size="sm" variant="ghost" onClick={() => setEdit(c)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
        ]} />
      )}
      {edit && <CategoryForm category={edit === 'new' ? null : edit} garments={garments.data ?? []} onClose={() => setEdit(null)} />}
    </Card>
  )
}

function CategoryForm({ category, garments, onClose }: { category: FabricCategory | null; garments: Garment[]; onClose: () => void }) {
  const [f, setF] = useState({ name: category?.name ?? '', description: category?.description ?? '', isActive: category?.isActive ?? true, sortOrder: category?.sortOrder ?? 0, garmentIds: category?.garmentIds ?? [] as string[] })
  const save = useAction(() => category ? put(`/admin/fabric/categories/${category.id}`, f) : post('/admin/fabric/categories', f), { success: 'Category saved', invalidate: [['fabric-categories'], ['fabric-garments'], ['stock']], onDone: onClose })
  const toggle = (id: string) => setF(s => ({ ...s, garmentIds: s.garmentIds.includes(id) ? s.garmentIds.filter(x => x !== id) : [...s.garmentIds, id] }))
  return (
    <Modal open title={category ? 'Edit category' : 'New category'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={f.name.trim().length < 2} onClick={() => save.mutate()}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Category name"><Input value={f.name} maxLength={60} placeholder="e.g. Shirt, Pant, Kurta" onChange={e => setF({ ...f, name: e.target.value })} autoFocus /></Field>
        <Field label="Description"><Textarea rows={2} value={f.description} maxLength={300} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        <Field label="Display order"><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
        <div>
          <p className="label">Garments cut from this category</p>
          <div className="grid grid-cols-2 gap-2">
            {garments.map(g => (
              <label key={g.id} className="flex items-center gap-2 rounded-lg border border-slate-200 px-3 py-2 text-sm">
                <input type="checkbox" checked={f.garmentIds.includes(g.id)} onChange={() => toggle(g.id)} />
                <span>{g.name}{g.fabricCategoryId && g.fabricCategoryId !== category?.id && <span className="block text-[11px] text-amber-600">moves from another category</span>}</span>
              </label>
            ))}
          </div>
          <p className="mt-1 text-xs text-slate-400">When a customer picks fabric for these garments, this category is selected first.</p>
        </div>
        <Active value={f.isActive} onChange={v => setF({ ...f, isActive: v })} hint="Switch off to remove it from the customer app’s filters." />
      </div>
    </Modal>
  )
}

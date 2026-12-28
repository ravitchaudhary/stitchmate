import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select } from '../components/ui'

interface Category { id: string; name: string; gender: string; sortOrder: number; isActive: boolean }
interface SubCategory { id: string; categoryId: string; categoryName: string; gender: string; name: string; sortOrder: number; isActive: boolean; garmentCount: number }

const GENDERS = [['Male', "Men's"], ['Female', "Women's"], ['Unisex', 'Unisex']] as const

export default function Categories() {
  const { has } = useAuth()
  const manage = has('catalog.manage')
  const cats = useQuery({ queryKey: ['categories-all'], queryFn: () => get<Category[]>('/admin/catalog/categories') })
  const subs = useQuery({ queryKey: ['subcategories'], queryFn: () => get<SubCategory[]>('/admin/catalog/subcategories') })
  const [cat, setCat] = useState<Category | 'new' | null>(null)
  const [sub, setSub] = useState<SubCategory | 'new' | null>(null)
  return (
    <>
      <PageHeader title="Categories & sub-categories" subtitle="Customers pick a category (for example Men's Wear), then a sub-category (Full Shirt, Half Shirt), then the garment." />
      <div className="mb-8">
        <div className="mb-3 flex items-center justify-between">
          <h2 className="font-display text-lg font-semibold text-brand-800">Categories</h2>
          {manage && <Button variant="primary" onClick={() => setCat('new')}><Plus className="h-4 w-4" />New category</Button>}
        </div>
        <Card pad={false}>
          {!cats.data ? <Loading /> : <DataTable rows={cats.data} rowKey={c => c.id} columns={[
            { header: 'Category', cell: c => <span className="font-medium">{c.name}</span> },
            { header: 'For', cell: c => GENDERS.find(g => g[0] === c.gender)?.[1] ?? c.gender },
            { header: 'Sub-categories', cell: c => subs.data?.filter(s => s.categoryId === c.id).length ?? 0 },
            { header: 'Order', cell: c => c.sortOrder },
            { header: 'Status', cell: c => <Badge tone={c.isActive ? 'green' : 'slate'}>{c.isActive ? 'Active' : 'Inactive'}</Badge> },
            { header: '', cell: c => manage && <Button size="sm" variant="ghost" onClick={() => setCat(c)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
          ]} />}
        </Card>
      </div>
      <div>
        <div className="mb-3 flex items-center justify-between">
          <h2 className="font-display text-lg font-semibold text-brand-800">Sub-categories</h2>
          {manage && <Button variant="primary" disabled={!cats.data?.length} onClick={() => setSub('new')}><Plus className="h-4 w-4" />New sub-category</Button>}
        </div>
        <Card pad={false}>
          {!subs.data ? <Loading /> : <DataTable rows={subs.data} rowKey={s => s.id} columns={[
            { header: 'Sub-category', cell: s => <span className="font-medium">{s.name}</span> },
            { header: 'Category', cell: s => s.categoryName },
            { header: 'Garments', cell: s => s.garmentCount },
            { header: 'Order', cell: s => s.sortOrder },
            { header: 'Status', cell: s => <Badge tone={s.isActive ? 'green' : 'slate'}>{s.isActive ? 'Active' : 'Inactive'}</Badge> },
            { header: '', cell: s => manage && <Button size="sm" variant="ghost" onClick={() => setSub(s)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
          ]} />}
        </Card>
      </div>
      {cat && <CategoryForm cat={cat === 'new' ? null : cat} onClose={() => setCat(null)} />}
      {sub && cats.data && <SubForm sub={sub === 'new' ? null : sub} cats={cats.data} onClose={() => setSub(null)} />}
    </>
  )
}

function CategoryForm({ cat, onClose }: { cat: Category | null; onClose: () => void }) {
  const [f, setF] = useState({ name: cat?.name ?? '', gender: cat?.gender ?? 'Male', sortOrder: cat?.sortOrder ?? 0, isActive: cat?.isActive ?? true, imageUrl: null as string | null })
  const save = useAction(() => cat ? put(`/admin/catalog/categories/${cat.id}`, f) : post('/admin/catalog/categories', f), { success: 'Category saved', invalidate: [['categories-all'], ['categories'], ['garments'], ['subcategories']], onDone: onClose })
  return (
    <Modal open title={cat ? 'Edit category' : 'New category'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.name.trim()} onClick={() => save.mutate()}>Save</Button></>}>
      <Field label="Name"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} placeholder="Men's Wear" /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="For"><Select value={f.gender} onChange={e => setF({ ...f, gender: e.target.value })}>{GENDERS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</Select></Field>
        <Field label="Display order"><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
      </div>
      <label className="mt-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => setF({ ...f, isActive: e.target.checked })} />Active (shown to customers)</label>
    </Modal>
  )
}

function SubForm({ sub, cats, onClose }: { sub: SubCategory | null; cats: Category[]; onClose: () => void }) {
  const [f, setF] = useState({ categoryId: sub?.categoryId ?? cats.find(c => c.isActive)?.id ?? '', name: sub?.name ?? '', sortOrder: sub?.sortOrder ?? 0, isActive: sub?.isActive ?? true })
  const save = useAction(() => sub ? put(`/admin/catalog/subcategories/${sub.id}`, f) : post('/admin/catalog/subcategories', f), { success: 'Sub-category saved', invalidate: [['subcategories'], ['garments']], onDone: onClose })
  return (
    <Modal open title={sub ? 'Edit sub-category' : 'New sub-category'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.name.trim() || !f.categoryId} onClick={() => save.mutate()}>Save</Button></>}>
      <Field label="Category"><Select value={f.categoryId} onChange={e => setF({ ...f, categoryId: e.target.value })}>{cats.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
      <Field label="Name"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} placeholder="Full Shirt" /></Field>
      <Field label="Display order"><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
      <label className="mt-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => setF({ ...f, isActive: e.target.checked })} />Active (shown to customers)</label>
    </Modal>
  )
}

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Pencil, Trash2 } from 'lucide-react'
import { del, get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { dateTime } from '../lib/format'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select, Textarea } from '../components/ui'
import { ImageField, Photo } from '../components/Photo'
import { BannerBody } from '../components/BannerPopup'

interface Banner { id: string; title: string; message: string | null; imageId: string | null; tone: string; audience: number; startsAtUtc: string; endsAtUtc: string; sortOrder: number; isActive: boolean; status: 'Live' | 'Scheduled' | 'Expired' | 'Off' }

export const TONES: Record<string, { label: string; cls: string }> = {
  offer: { label: 'Offer (gold)', cls: 'from-gold-500 to-gold-600 text-white' },
  festival: { label: 'Festival (violet)', cls: 'from-violet-600 to-fuchsia-600 text-white' },
  info: { label: 'Information (blue)', cls: 'from-brand-600 to-brand-800 text-white' },
  warning: { label: 'Notice (amber)', cls: 'from-amber-400 to-amber-500 text-amber-950' },
}
const AUDIENCE = [{ bit: 1, label: 'Customers' }, { bit: 2, label: 'Assistant tailors' }, { bit: 4, label: 'Delivery staff' }, { bit: 8, label: 'Admin panel users' }]
const STATUS_TONE = { Live: 'green', Scheduled: 'blue', Expired: 'slate', Off: 'amber' } as const

/** A <input type="datetime-local"> value (local time) from an ISO instant, and back. */
const toLocal = (iso: string) => { const d = new Date(iso); const p = (n: number) => String(n).padStart(2, '0'); return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}` }
const toIso = (local: string) => new Date(local).toISOString()
const inDays = (n: number) => toLocal(new Date(Date.now() + n * 86_400_000).toISOString())

export default function Banners() {
  const { data, isLoading } = useQuery({ queryKey: ['banners'], queryFn: () => get<Banner[]>('/admin/banners') })
  const [edit, setEdit] = useState<Banner | 'new' | null>(null)
  const remove = useAction((id: string) => del(`/admin/banners/${id}`), { success: 'Banner deleted', invalidate: [['banners'], ['banners-active']] })
  return (
    <>
      <PageHeader title="Banners" subtitle="Offers, festival greetings and notices shown to customers, tailors, delivery staff or admin users for the time you set. They disappear by themselves when they expire."
        actions={<Button variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New banner</Button>} />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : <DataTable rows={data} rowKey={b => b.id} empty={<p className="py-10 text-center text-sm text-slate-500">No banners yet. Add one for the next offer or festival.</p>} columns={[
          { header: '', cell: b => b.imageId ? <Photo id={b.imageId} size={44} zoom={false} /> : <span className={`grid h-11 w-11 place-items-center rounded-lg bg-gradient-to-br text-lg font-bold ${TONES[b.tone]?.cls}`}>{(b.title || b.message || '•')[0]}</span> },
          { header: 'Banner', cell: b => <div className="max-w-sm"><p className="font-medium">{b.title || <span className="text-slate-400">(no title)</span>}</p>{b.message && <p className="truncate text-xs text-slate-500">{b.message}</p>}</div> },
          { header: 'Shown to', cell: b => <div className="flex flex-wrap gap-1">{AUDIENCE.filter(a => b.audience & a.bit).map(a => <Badge key={a.bit}>{a.label}</Badge>)}</div> },
          { header: 'Starts', cell: b => <span className="text-slate-500">{dateTime(b.startsAtUtc)}</span> },
          { header: 'Expires', cell: b => <span className="text-slate-500">{dateTime(b.endsAtUtc)}</span> },
          { header: 'Status', cell: b => <Badge tone={STATUS_TONE[b.status]}>{b.status}</Badge> },
          { header: '', cell: b => <div className="flex gap-1"><Button size="sm" variant="ghost" onClick={() => setEdit(b)}><Pencil className="h-3.5 w-3.5" />Edit</Button><Button size="sm" variant="ghost" onClick={() => confirm(`Delete "${b.title}"?`) && remove.mutate(b.id)}><Trash2 className="h-3.5 w-3.5 text-rose-600" /></Button></div> },
        ]} />}
      </Card>
      {edit && <Form banner={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
    </>
  )
}

function Form({ banner, onClose }: { banner: Banner | null; onClose: () => void }) {
  const [f, setF] = useState({
    title: banner?.title ?? '', message: banner?.message ?? '', imageId: banner?.imageId ?? null as string | null, tone: banner?.tone ?? 'offer', audience: banner?.audience ?? 1,
    startsAt: toLocal(banner?.startsAtUtc ?? new Date().toISOString()), endsAt: banner ? toLocal(banner.endsAtUtc) : inDays(7), sortOrder: banner?.sortOrder ?? 0, isActive: banner?.isActive ?? true,
  })
  const bad = !f.title.trim() && !f.message.trim() && !f.imageId ? 'Add a title, a message or a picture.' : !f.audience ? 'Choose who should see it.' : !f.startsAt || !f.endsAt ? 'Set the start and the expiry.' : new Date(f.endsAt) <= new Date(f.startsAt) ? 'The expiry must be after the start.' : !banner && new Date(f.endsAt) <= new Date() ? 'The expiry is already in the past.' : ''
  const save = useAction(() => {
    const body = { title: f.title, message: f.message || null, imageId: f.imageId, tone: f.tone, audience: f.audience, startsAtUtc: toIso(f.startsAt), endsAtUtc: toIso(f.endsAt), sortOrder: f.sortOrder, isActive: f.isActive }
    return banner ? put(`/admin/banners/${banner.id}`, body) : post('/admin/banners', body)
  }, { success: 'Saved', invalidate: [['banners'], ['banners-active']], onDone: onClose })
  const toggle = (bit: number) => setF(s => ({ ...s, audience: s.audience ^ bit }))
  return (
    <Modal open wide title={banner ? 'Edit banner' : 'New banner'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!!bad} onClick={() => save.mutate()}>Save</Button></>}>
      <p className="label">Preview (this is how it pops up in the apps and the admin panel)</p>
      <div className="mb-4 overflow-hidden rounded-2xl ring-1 ring-slate-200">
        {f.title.trim() || f.message.trim() || f.imageId ? <BannerBody b={f} /> : <p className="bg-slate-50 p-6 text-center text-sm text-slate-400">Nothing to show yet</p>}
      </div>
      <Field label="Title (optional)" hint="Shown at the top if you add one, e.g. Happy Diwali! Leave it empty for a picture-only banner."><Input value={f.title} maxLength={80} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
      <Field label="Message (optional)"><Textarea value={f.message} maxLength={500} onChange={e => setF({ ...f, message: e.target.value })} placeholder="e.g. Flat 20% off on stitching till 15 Nov." /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Colour"><Select value={f.tone} onChange={e => setF({ ...f, tone: e.target.value })}>{Object.entries(TONES).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}</Select></Field>
        <Field label="Display order" hint="Lower numbers show first."><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
      </div>
      <Field label="Picture (optional)" hint="Shown at full size below the text. Use a wide or portrait offer poster; it is not cropped."><ImageField value={f.imageId} onChange={id => setF({ ...f, imageId: id })} size={80} /></Field>
      <p className="label">Show it to</p>
      <div className="mb-4 flex flex-wrap gap-x-5 gap-y-2">{AUDIENCE.map(a => <label key={a.bit} className="flex items-center gap-2 text-sm"><input type="checkbox" checked={!!(f.audience & a.bit)} onChange={() => toggle(a.bit)} />{a.label}</label>)}</div>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Starts"><Input type="datetime-local" value={f.startsAt} onChange={e => setF({ ...f, startsAt: e.target.value })} /></Field>
        <Field label="Expires" hint="It stops showing after this time."><Input type="datetime-local" value={f.endsAt} onChange={e => setF({ ...f, endsAt: e.target.value })} /></Field>
      </div>
      <div className="-mt-1 mb-3 flex flex-wrap items-center gap-2 text-xs text-slate-500">Expires in:{[1, 3, 7, 15, 30].map(d => <button key={d} type="button" className="rounded-full border border-slate-200 px-2.5 py-1 hover:bg-slate-50" onClick={() => setF({ ...f, endsAt: toLocal(new Date(new Date(f.startsAt).getTime() + d * 86_400_000).toISOString()) })}>{d} day{d > 1 ? 's' : ''}</button>)}</div>
      <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={e => setF({ ...f, isActive: e.target.checked })} />Switched on (untick to hide it without deleting)</label>
      {bad && <p className="mt-3 text-sm text-rose-600">{bad}</p>}
    </Modal>
  )
}

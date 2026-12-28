import { useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Camera, ImageOff, ImagePlus, Loader2, Trash2, X } from 'lucide-react'
import clsx from 'clsx'
import { api, errorMessage, get } from '../lib/api'
import { Modal } from './ui'

type Kind = 'QualityDefect' | 'CatalogImage'

/** Loads a private image through a short-lived signed link; click to enlarge. */
export function Photo({ id, size = 56, className, zoom = true }: { id: string; size?: number; className?: string; zoom?: boolean }) {
  const [open, setOpen] = useState(false)
  const q = useQuery({ queryKey: ['photo-url', id], queryFn: () => get<{ url: string }>(`/attachments/${id}/url`), staleTime: 8 * 60_000 })
  const box = { width: size, height: size }
  if (q.isError) return <span style={box} className={clsx('grid shrink-0 place-items-center rounded-lg bg-slate-100 text-slate-400', className)}><ImageOff className="h-4 w-4" /></span>
  if (!q.data) return <span style={box} className={clsx('grid shrink-0 place-items-center rounded-lg bg-slate-100', className)}><Loader2 className="h-4 w-4 animate-spin text-slate-400" /></span>
  return (
    <>
      <button type="button" onClick={() => zoom && setOpen(true)} style={box} className={clsx('shrink-0 overflow-hidden rounded-lg ring-1 ring-slate-200 transition hover:ring-brand-400', className)} aria-label="View image">
        <img src={q.data.url} alt="" className="h-full w-full object-cover" loading="lazy" />
      </button>
      <Modal open={open} wide title="Image" onClose={() => setOpen(false)}><img src={q.data.url} alt="" className="max-h-[70vh] w-full rounded-lg object-contain" /></Modal>
    </>
  )
}

/** Shrinks in the browser (max 1600px, JPEG 75%); re-encoding also drops EXIF. */
const shrink = (file: File) => new Promise<Blob>((resolve, reject) => {
  const img = new Image()
  img.onload = () => {
    const scale = Math.min(1, 1600 / Math.max(img.width, img.height))
    const c = document.createElement('canvas'); c.width = Math.round(img.width * scale); c.height = Math.round(img.height * scale)
    c.getContext('2d')!.drawImage(img, 0, 0, c.width, c.height)
    c.toBlob(b => (b ? resolve(b) : reject(new Error('Could not process the image.'))), 'image/jpeg', 0.75)
    URL.revokeObjectURL(img.src)
  }
  img.onerror = () => reject(new Error('That file is not a readable image.'))
  img.src = URL.createObjectURL(file)
})

async function uploadImage(file: File, kind: Kind, orderId?: string): Promise<string> {
  const fd = new FormData()
  fd.append('kind', kind)
  if (orderId) fd.append('orderId', orderId)
  fd.append('file', await shrink(file), 'image.jpg')
  const { data } = await api.post<{ id: string }>('/attachments', fd)
  return data.id
}

/** Up to `max` photos attached to an order (e.g. QC defects). Reports uploaded attachment ids. */
export function PhotoUploader({ kind, orderId, max = 3, onChange }: { kind: 'QualityDefect'; orderId: string; max?: number; onChange: (ids: string[]) => void }) {
  const [ids, setIds] = useState<string[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const input = useRef<HTMLInputElement>(null)
  const update = (next: string[]) => { setIds(next); onChange(next) }

  const add = async (files: FileList | null) => {
    if (!files?.length) return
    setBusy(true); setError('')
    try {
      const next = [...ids]
      for (const f of Array.from(files).slice(0, max - ids.length)) next.push(await uploadImage(f, kind, orderId))
      update(next)
    } catch (e) { setError(errorMessage(e) || (e as Error).message) } finally { setBusy(false); if (input.current) input.current.value = '' }
  }
  const remove = async (id: string) => { await api.delete(`/attachments/${id}`).catch(() => {}); update(ids.filter(x => x !== id)) }

  return (
    <div>
      <div className="flex flex-wrap items-center gap-2">
        {ids.map(id => (
          <span key={id} className="relative"><Photo id={id} size={64} />
            <button type="button" onClick={() => remove(id)} className="absolute -right-1.5 -top-1.5 grid h-5 w-5 place-items-center rounded-full bg-rose-600 text-white shadow" aria-label="Remove photo"><X className="h-3 w-3" /></button>
          </span>
        ))}
        {ids.length < max && (
          <button type="button" disabled={busy} onClick={() => input.current?.click()} className="flex h-16 w-24 flex-col items-center justify-center gap-1 rounded-lg border border-dashed border-brand-400 text-xs font-medium text-brand-700 transition hover:bg-brand-50 disabled:opacity-60">
            {busy ? <Loader2 className="h-4 w-4 animate-spin" /> : <Camera className="h-4 w-4" />}{busy ? 'Uploading' : 'Add photo'}
          </button>
        )}
      </div>
      <input ref={input} type="file" accept="image/jpeg,image/png,image/*" multiple className="hidden" onChange={e => add(e.target.files)} />
      {error && <p className="mt-2 text-sm text-rose-600">{error}</p>}
    </div>
  )
}

/**
 * Single catalogue image (garment, design option, fabric, measurement guide), stored in private object storage.
 * `value` is the saved attachment id; the new id is only linked when the parent record is saved. An upload that is
 * never saved is purged automatically after 24 hours.
 */
export function ImageField({ value, onChange, size = 96 }: { value: string | null | undefined; onChange: (id: string | null) => void; size?: number }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const input = useRef<HTMLInputElement>(null)

  const pick = async (files: FileList | null) => {
    const f = files?.[0]
    if (!f) return
    setBusy(true); setError('')
    try { onChange(await uploadImage(f, 'CatalogImage')) }
    catch (e) { setError(errorMessage(e) || (e as Error).message) }
    finally { setBusy(false); if (input.current) input.current.value = '' }
  }

  return (
    <div>
      <div className="flex items-center gap-3">
        {value ? <Photo id={value} size={size} /> : (
          <button type="button" onClick={() => input.current?.click()} disabled={busy} style={{ width: size, height: size }} className="flex flex-col items-center justify-center gap-1 rounded-lg border border-dashed border-brand-400 text-xs font-medium text-brand-700 transition hover:bg-brand-50 disabled:opacity-60">
            {busy ? <Loader2 className="h-5 w-5 animate-spin" /> : <ImagePlus className="h-5 w-5" />}{busy ? 'Uploading' : 'Add image'}
          </button>
        )}
        {value && (
          <div className="flex flex-col gap-1.5">
            <button type="button" onClick={() => input.current?.click()} disabled={busy} className="btn btn-secondary btn-sm">{busy ? 'Uploading…' : 'Replace'}</button>
            <button type="button" onClick={() => onChange(null)} disabled={busy} className="btn btn-ghost btn-sm text-rose-600"><Trash2 className="h-3.5 w-3.5" />Remove</button>
          </div>
        )}
      </div>
      <input ref={input} type="file" accept="image/jpeg,image/png,image/*" className="hidden" onChange={e => pick(e.target.files)} />
      {error && <p className="mt-2 text-sm text-rose-600">{error}</p>}
    </div>
  )
}

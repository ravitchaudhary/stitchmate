import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Loader2, X } from 'lucide-react'
import { get } from '../lib/api'
import { TONES } from '../pages/Banners'

export interface ActiveBanner { id: string; title: string; message: string | null; imageId: string | null; tone: string; endsAtUtc: string }

/** The picture at full width and its own proportions; nothing is cropped. */
export function FullImage({ id }: { id: string }) {
  const q = useQuery({ queryKey: ['photo-url', id], queryFn: () => get<{ url: string }>(`/attachments/${id}/url`), staleTime: 8 * 60_000 })
  if (!q.data) return <div className="grid h-48 place-items-center">{q.isError ? null : <Loader2 className="h-6 w-6 animate-spin text-white/80" />}</div>
  return <img src={q.data.url} alt="" className="block w-full" />
}

/** Title on top (only if there is one), then the message, then the picture at full size. Whatever is missing is not shown. */
export function BannerBody({ b }: { b: { title?: string | null; message?: string | null; imageId?: string | null; tone: string } }) {
  const title = b.title?.trim(), message = b.message?.trim()
  return (
    <div className={`bg-gradient-to-br ${TONES[b.tone]?.cls}`}>
      {(title || message) && (
        <div className="px-6 pb-4 pt-5 pr-14">
          {title && <p className="font-display text-2xl font-bold leading-tight">{title}</p>}
          {message && <p className={`text-base opacity-95 ${title ? 'mt-2' : ''}`}>{message}</p>}
        </div>
      )}
      {b.imageId && <FullImage id={b.imageId} />}
    </div>
  )
}

/** After sign-in, pops up the live banners meant for admin users, one after another. They show every time the panel is opened or someone signs in (nothing is remembered between visits). */
export default function BannerPopup() {
  const { data } = useQuery({ queryKey: ['banners-active'], queryFn: () => get<ActiveBanner[]>('/banners/active'), refetchInterval: 5 * 60_000 })
  const [seen, setSeen] = useState<string[]>([])
  const queue = (data ?? []).filter(b => !seen.includes(b.id) && new Date(b.endsAtUtc) > new Date())
  const b = queue[0]
  useEffect(() => { if (!b) return; const h = (e: KeyboardEvent) => e.key === 'Escape' && close(); window.addEventListener('keydown', h); return () => window.removeEventListener('keydown', h) })
  if (!b) return null
  const close = () => { setSeen([...seen, b.id]) }
  return (
    <div className="fixed inset-0 z-[60] grid place-items-center bg-slate-950/70 p-4 backdrop-blur-sm print:hidden" role="dialog" aria-modal="true" aria-label={b.title || 'Notice'}>
      <div className="flex max-h-[92vh] w-full max-w-3xl flex-col">
        <div className="relative overflow-y-auto rounded-3xl shadow-2xl">
          <BannerBody b={b} />
          <button onClick={close} className="absolute right-3 top-3 grid h-9 w-9 place-items-center rounded-full bg-black/45 text-white hover:bg-black/60" aria-label={queue.length > 1 ? 'Next notice' : 'Close'}><X className="h-5 w-5" /></button>
        </div>
      </div>
    </div>
  )
}

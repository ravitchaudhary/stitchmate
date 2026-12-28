import { useEffect, useRef, useState } from 'react'
import { ActivityIndicator, AppState, Image, Modal, Pressable, ScrollView, Text, View } from 'react-native'
import { useQuery } from '@tanstack/react-query'
import { LinearGradient } from 'expo-linear-gradient'
import { Ionicons } from '@expo/vector-icons'
import { get } from '../lib/api'
import { useAuth } from '../lib/auth'
import { colors } from '../lib/theme'

export interface PromoBanner { id: string; title: string; message: string | null; imageId: string | null; tone: string; endsAtUtc: string }

const TONES: Record<string, { grad: [string, string]; text: string }> = {
  offer: { grad: [colors.gold, colors.goldDark], text: '#fff' },
  festival: { grad: ['#7c3aed', '#c026d3'], text: '#fff' },
  info: { grad: [colors.brand, colors.brandDark], text: '#fff' },
  warning: { grad: ['#fbbf24', '#f59e0b'], text: '#451a03' },
}

/** The picture at full width and its own proportions: nothing is cropped. */
function FullImage({ id }: { id: string }) {
  const q = useQuery({ queryKey: ['photo-url', id], queryFn: () => get<{ url: string }>(`/attachments/${id}/url`), staleTime: 8 * 60_000 })
  const [ratio, setRatio] = useState<number | null>(null)
  const url = q.data?.url
  useEffect(() => { if (url) Image.getSize(url, (w, h) => setRatio(w / h), () => setRatio(1.5)) }, [url])
  if (!url || !ratio) return <View style={{ height: 220, alignItems: 'center', justifyContent: 'center' }}>{q.isError ? <Ionicons name="image-outline" size={28} color="#fff" /> : <ActivityIndicator color="#fff" />}</View>
  return <Image source={{ uri: url }} style={{ width: '100%', aspectRatio: ratio }} resizeMode="contain" />
}

/** Title on top (only if there is one), then the message, then the picture at full size. Whatever is missing is simply not shown. */
function BannerBody({ b }: { b: PromoBanner }) {
  const t = TONES[b.tone] ?? TONES.offer
  const title = b.title?.trim(), message = b.message?.trim()
  return (
    <LinearGradient colors={t.grad} start={{ x: 0, y: 0 }} end={{ x: 1, y: 1 }}>
      {(title || message) ? (
        <View style={{ padding: 20, paddingRight: 56 }}>
          {title ? <Text style={{ color: t.text, fontSize: 24, fontWeight: '800', letterSpacing: -0.3 }}>{title}</Text> : null}
          {message ? <Text style={{ color: t.text, opacity: 0.93, fontSize: 16, marginTop: title ? 8 : 0, lineHeight: 22 }}>{message}</Text> : null}
        </View>
      ) : null}
      {b.imageId ? <FullImage id={b.imageId} /> : null}
    </LinearGradient>
  )
}

/** The live banners for the signed-in user (the server picks them by who they are and the dates the admin set). */
export const useBanners = () => useQuery({ queryKey: ['banners-active'], queryFn: () => get<PromoBanner[]>('/banners/active'), staleTime: 60_000 })

/** Pops the live banners up every time the app is opened (a fresh start, or coming back from the background), one after another. Popup only. */
export default function PromoBanners() {
  const { user } = useAuth()
  const { data, refetch } = useBanners()
  const [index, setIndex] = useState(0)
  const [open, setOpen] = useState(false)
  const live = (data ?? []).filter(b => new Date(b.endsAtUtc) > new Date())
  const armed = useRef(true) // true = the next chance to show it is an app open that has not been shown yet
  const show = () => { if (user && live.length) { setIndex(0); setOpen(true); armed.current = false } }
  useEffect(() => { if (armed.current) show() }, [data, user]) // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    const sub = AppState.addEventListener('change', st => {
      if (st === 'active') { armed.current = true; refetch().then(() => { if (armed.current) show() }) }
    })
    return () => sub.remove()
  }, [user, live.length]) // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { if (!user) { armed.current = true; setOpen(false) } }, [user])
  const b = live[index]
  if (!open || !b) return null
  const last = index >= live.length - 1
  const next = () => (last ? setOpen(false) : setIndex(index + 1))
  return (
    <Modal visible transparent animationType="fade" onRequestClose={() => setOpen(false)}>
      <View style={{ flex: 1, backgroundColor: 'rgba(8,15,30,0.72)', justifyContent: 'center', padding: 12 }}>
        <View style={{ maxHeight: '90%', borderRadius: 22, overflow: 'hidden' }}>
          <ScrollView bounces={false}><BannerBody b={b} /></ScrollView>
          {live.length > 1 ? <View style={{ position: 'absolute', top: 16, left: 14, backgroundColor: 'rgba(0,0,0,0.45)', borderRadius: 12, paddingHorizontal: 10, paddingVertical: 4 }}><Text style={{ color: '#fff', fontSize: 12, fontWeight: '700' }}>{index + 1} / {live.length}</Text></View> : null}
          <Pressable onPress={next} hitSlop={10} accessibilityLabel={last ? 'Close' : 'Next offer'} style={{ position: 'absolute', top: 12, right: 12, width: 36, height: 36, borderRadius: 18, backgroundColor: 'rgba(0,0,0,0.45)', alignItems: 'center', justifyContent: 'center' }}>
            <Ionicons name="close" size={22} color="#fff" />
          </Pressable>
        </View>
      </View>
    </Modal>
  )
}

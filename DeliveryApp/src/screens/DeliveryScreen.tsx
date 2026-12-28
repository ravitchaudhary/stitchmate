import { useState } from 'react'
import { Alert, Image, Linking, Text, View } from 'react-native'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigation, useRoute, type RouteProp } from '@react-navigation/native'
import { get, request, uploadPhoto } from '../lib/api'
import { takeProofPhoto } from '../lib/photos'
import { colors } from '../lib/theme'
import { day, type Delivery } from '../lib/types'
import type { RootParams } from '../navigation'
import { Banner, Button, Card, Chip, Field, Header, Loading, Row, Screen, SectionTitle } from '../components/ui'
import { StatusTag } from './DeliveriesScreen'

type Method = 'Cash' | 'Upi' | 'Card'

export default function DeliveryScreen() {
  const nav = useNavigation()
  const { id } = useRoute<RouteProp<RootParams, 'Delivery'>>().params
  const qc = useQueryClient()
  const { data: d, error, refetch } = useQuery({ queryKey: ['delivery', id], queryFn: () => get<Delivery>(`/delivery/tasks/${id}`) })
  const [code, setCode] = useState('')
  const [receivedBy, setReceivedBy] = useState('')
  const [method, setMethod] = useState<Method | null>(null)
  const [photo, setPhoto] = useState<string | null>(null)
  const [reason, setReason] = useState<string | null>(null)
  const [busy, setBusy] = useState<string | null>(null)
  const [problem, setProblem] = useState('')

  if (error) return <Screen><Header title="Delivery" onBack={nav.goBack} /><Banner tone="red">{(error as Error).message}</Banner><Button title="Try again" variant="secondary" onPress={() => void refetch()} /></Screen>
  if (!d) return <Screen><Header title="Delivery" onBack={nav.goBack} /><Loading /></Screen>

  const act = async (key: string, fn: () => Promise<Delivery>, done?: string) => {
    setBusy(key); setProblem('')
    try {
      const next = await fn()
      qc.setQueryData(['delivery', id], next)
      await qc.invalidateQueries({ queryKey: ['deliveries'] })
      if (done) Alert.alert(done)
    } catch (e) {
      setProblem((e as Error).message)
      void refetch()
    } finally { setBusy(null) }
  }

  const start = () => act('start', () => request<Delivery>('POST', `/delivery/tasks/${id}/start`, {}, { headers: { 'Idempotency-Key': `start-${id}` } }))
  const deliver = () => act('deliver', async () => {
    // The photo goes up first; the server only accepts it while this parcel is out for delivery.
    const photoId = photo ? (await uploadPhoto('DeliveryProof', d.orderId, photo, `proof-${id}-${photo.slice(-24)}`)).id : null
    return request<Delivery>('POST', `/delivery/tasks/${id}/deliver`, { code, receivedBy: receivedBy.trim(), collectedAmount: d.balanceToCollect, method: d.balanceToCollect > 0 ? method : null, photoId })
  }, 'Delivered. Well done!')
  const fail = () => act('fail', () => request<Delivery>('POST', `/delivery/tasks/${id}/fail`, { reason: reason!.trim() }, { headers: { 'Idempotency-Key': `fail-${id}` } }))

  const confirmDeliver = () => {
    if (d.balanceToCollect > 0) {
      Alert.alert('Money received?', `Have you received ₹${d.balanceToCollect.toLocaleString('en-IN')} by ${method === 'Upi' ? 'UPI' : method?.toLowerCase()}?`, [{ text: 'Not yet', style: 'cancel' }, { text: 'Yes, received', onPress: () => void deliver() }])
    } else void deliver()
  }
  const addPhoto = async () => { try { setPhoto((await takeProofPhoto()) ?? photo) } catch (e) { setProblem((e as Error).message) } }
  const maps = () => void Linking.openURL(`https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(`${d.address} ${d.postalCode ?? ''}`)}`)
  const ready = code.length === 6 && receivedBy.trim().length >= 2 && (d.balanceToCollect === 0 || !!method)

  return (
    <Screen onRefresh={() => void refetch()}>
      <Header title={d.orderNumber} subtitle={day(d.scheduledUtc)} onBack={nav.goBack} right={<StatusTag status={d.status} />} />
      {problem ? <Banner tone="red">{problem}</Banner> : null}

      <Card>
        <Text style={{ fontSize: 19, fontWeight: '800', color: colors.brandDark }}>{d.customerName}</Text>
        <Text style={{ color: colors.muted, marginTop: 6, lineHeight: 20 }}>{d.address} {d.postalCode}</Text>
        {(d.status === 'Assigned' || d.status === 'OutForDelivery') && (
          <View style={{ flexDirection: 'row', gap: 10, marginTop: 14 }}>
            <Button title="Call" icon="call-outline" variant="secondary" style={{ flex: 1, height: 44 }} onPress={() => void Linking.openURL(`tel:${d.customerPhone}`)} />
            <Button title="Directions" icon="navigate-outline" variant="secondary" style={{ flex: 1, height: 44 }} onPress={maps} />
          </View>
        )}
      </Card>
      {d.note ? <Banner tone="blue">Note from the shop: {d.note}</Banner> : null}

      <SectionTitle>Parcel</SectionTitle>
      <Card>
        {d.items.map((i, n) => <Row key={n} label={i.garment} value={`× ${i.quantity}`} />)}
        <Row label={d.status === 'Delivered' ? 'Collected' : 'Collect at the door'} bold value={d.status === 'Delivered' ? `₹${d.cashCollected.toLocaleString('en-IN')}` : d.balanceToCollect > 0 ? `₹${d.balanceToCollect.toLocaleString('en-IN')}` : 'Nothing — paid'} />
      </Card>

      {d.status === 'Assigned' && <Button title="I have the parcel — start delivery" icon="bicycle-outline" onPress={() => void start()} loading={busy === 'start'} />}

      {d.status === 'OutForDelivery' && (
        <>
          <SectionTitle>Hand over</SectionTitle>
          <Card>
            <Field label="6-digit code from the customer" value={code} onChangeText={v => setCode(v.replace(/\D/g, '').slice(0, 6))} keyboardType="number-pad" maxLength={6} />
            <Field label="Received by (name)" value={receivedBy} onChangeText={setReceivedBy} />
            {d.balanceToCollect > 0 && (
              <>
                <Text style={{ color: colors.muted, fontWeight: '600', marginBottom: 6 }}>How was ₹{d.balanceToCollect.toLocaleString('en-IN')} paid?</Text>
                <View style={{ flexDirection: 'row', flexWrap: 'wrap', marginBottom: 8 }}>
                  {(['Cash', 'Upi', 'Card'] as const).map(m => <Chip key={m} label={m === 'Upi' ? 'UPI' : m} selected={method === m} onPress={() => setMethod(m)} />)}
                </View>
              </>
            )}
            {photo ? <Image source={{ uri: photo }} style={{ width: '100%', height: 180, borderRadius: 14, marginBottom: 10 }} /> : null}
            <Button title={photo ? 'Retake photo' : 'Add a photo (optional)'} icon="camera-outline" variant="secondary" onPress={() => void addPhoto()} />
          </Card>
          <Button title="Complete delivery" icon="checkmark-done-outline" variant="gold" onPress={confirmDeliver} loading={busy === 'deliver'} disabled={!ready} />
          {!ready && <Text style={{ color: colors.muted, textAlign: 'center', fontSize: 12, marginTop: 6 }}>Enter the code and name{d.balanceToCollect > 0 ? ', and choose how it was paid' : ''}.</Text>}
        </>
      )}

      {(d.status === 'Assigned' || d.status === 'OutForDelivery') && (
        reason === null
          ? <Button title="Could not deliver" variant="ghost" style={{ marginTop: 12 }} onPress={() => setReason('')} />
          : (
            <Card style={{ marginTop: 12 }}>
              <Field label="What happened?" value={reason} onChangeText={setReason} multiline />
              <View style={{ flexDirection: 'row', gap: 10 }}>
                <Button title="Back" variant="secondary" style={{ flex: 1 }} onPress={() => setReason(null)} />
                <Button title="Report" variant="danger" style={{ flex: 1 }} disabled={reason.trim().length < 3} loading={busy === 'fail'} onPress={() => void fail()} />
              </View>
            </Card>
          )
      )}

      {d.status === 'Delivered' && <Banner tone="green">Received by {d.receivedBy}{d.collectedMethod ? ` · paid by ${d.collectedMethod === 'Upi' ? 'UPI' : d.collectedMethod.toLowerCase()}` : ''}</Banner>}
      {d.status === 'Failed' && <Banner tone="red">Not delivered: {d.failureReason}. Return the parcel to the shop.</Banner>}
    </Screen>
  )
}

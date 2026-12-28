import { Text, View } from 'react-native'
import { useQuery } from '@tanstack/react-query'
import { useNavigation } from '@react-navigation/native'
import type { NativeStackNavigationProp } from '@react-navigation/native-stack'
import { Ionicons } from '@expo/vector-icons'
import { get } from '../lib/api'
import { useAuth } from '../lib/auth'
import { colors } from '../lib/theme'
import { STATUS_LABEL, day, type Delivery } from '../lib/types'
import type { RootParams } from '../navigation'
import { Banner, Card, Empty, Loading, Screen } from '../components/ui'

export const TONE: Record<Delivery['status'], { bg: string; fg: string }> = {
  Assigned: { bg: colors.blueBg, fg: colors.blue }, OutForDelivery: { bg: colors.amberBg, fg: colors.amber },
  Delivered: { bg: colors.greenBg, fg: colors.green }, Failed: { bg: colors.redBg, fg: colors.red },
}

export function StatusTag({ status }: { status: Delivery['status'] }) {
  return <View style={{ backgroundColor: TONE[status].bg, borderRadius: 999, paddingHorizontal: 10, paddingVertical: 4 }}><Text style={{ color: TONE[status].fg, fontWeight: '700', fontSize: 12 }}>{STATUS_LABEL[status]}</Text></View>
}

export default function DeliveriesScreen({ history }: { history: boolean }) {
  const nav = useNavigation<NativeStackNavigationProp<RootParams>>()
  const { user } = useAuth()
  const { data, isLoading, isRefetching, error, refetch } = useQuery({ queryKey: ['deliveries', history], queryFn: () => get<Delivery[]>(`/delivery/tasks?history=${history}`), refetchInterval: history ? false : 20_000 })
  const toCollect = data?.reduce((s, d) => s + d.balanceToCollect, 0) ?? 0

  return (
    <Screen onRefresh={() => void refetch()} refreshing={isRefetching}>
      <Text style={{ fontSize: 24, fontWeight: '800', color: colors.brandDark }}>{history ? 'History' : `Hello, ${user?.fullName.split(' ')[0]}`}</Text>
      <Text style={{ color: colors.muted, marginBottom: 16, marginTop: 2 }}>
        {history ? 'Your last 50 closed deliveries.' : data ? `${data.length} parcel${data.length === 1 ? '' : 's'} to deliver${toCollect > 0 ? ` · ₹${toCollect.toLocaleString('en-IN')} to collect` : ''}` : 'Your parcels'}
      </Text>
      {error ? <Banner tone="red">{(error as Error).message}</Banner> : null}
      {isLoading ? <Loading /> : !data?.length ? (
        <Empty icon="cube-outline" title={history ? 'Nothing here yet' : 'No parcels to deliver'} hint={history ? undefined : 'New deliveries appear here when the shop assigns them. Pull down to refresh.'} />
      ) : data.map(d => (
        <Card key={d.id} onPress={() => nav.navigate('Delivery', { id: d.id })}>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
            <Text style={{ fontWeight: '800', color: colors.brandDark }}>{d.orderNumber}</Text>
            <StatusTag status={d.status} />
          </View>
          <Text style={{ fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 8 }}>{d.customerName}</Text>
          <View style={{ flexDirection: 'row', gap: 6, marginTop: 4 }}><Ionicons name="location-outline" size={16} color={colors.faint} /><Text style={{ flex: 1, color: colors.muted }}>{d.address}</Text></View>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', marginTop: 10 }}>
            <Text style={{ color: colors.muted, fontSize: 12 }}>{day(d.scheduledUtc)}</Text>
            {history
              ? <Text style={{ color: colors.muted, fontSize: 12 }}>{d.cashCollected > 0 ? `Collected ₹${d.cashCollected.toLocaleString('en-IN')}` : d.failureReason ?? ''}</Text>
              : <Text style={{ fontWeight: '800', color: d.balanceToCollect > 0 ? colors.red : colors.green }}>{d.balanceToCollect > 0 ? `Collect ₹${d.balanceToCollect.toLocaleString('en-IN')}` : 'Already paid'}</Text>}
          </View>
        </Card>
      ))}
    </Screen>
  )
}

import { Alert, Text, View } from 'react-native'
import { useAuth } from '../lib/auth'
import { colors } from '../lib/theme'
import { Button, Card, Row, Screen } from '../components/ui'
import ServerSetting from '../components/ServerSetting'

export default function ProfileScreen() {
  const { user, signOut } = useAuth()
  return (
    <Screen>
      <Text style={{ fontSize: 24, fontWeight: '800', color: colors.brandDark, marginBottom: 16 }}>Profile</Text>
      <Card>
        <Row label="Name" value={user?.fullName ?? ''} />
        <Row label="Email" value={user?.email ?? ''} />
        <Row label="Phone" value={user?.phone ?? ''} />
      </Card>
      <ServerSetting />
      <View style={{ marginTop: 8 }}>
        <Button title="Sign out" variant="secondary" icon="log-out-outline" onPress={() => Alert.alert('Sign out?', 'You will need your email and password to sign in again.', [{ text: 'Stay', style: 'cancel' }, { text: 'Sign out', style: 'destructive', onPress: () => void signOut() }])} />
      </View>
    </Screen>
  )
}

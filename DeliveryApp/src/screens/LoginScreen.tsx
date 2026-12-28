import { useState } from 'react'
import { KeyboardAvoidingView, Platform, ScrollView, Text, View } from 'react-native'
import { SafeAreaView } from 'react-native-safe-area-context'
import { LinearGradient } from 'expo-linear-gradient'
import { Ionicons } from '@expo/vector-icons'
import { useAuth } from '../lib/auth'
import { colors } from '../lib/theme'
import { Banner, Button, Field } from '../components/ui'
import ServerSetting from '../components/ServerSetting'

export default function LoginScreen() {
  const { signIn } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [err, setErr] = useState('')
  const [busy, setBusy] = useState(false)
  const go = async () => {
    setErr(''); setBusy(true)
    try { await signIn(email.trim(), password) } catch (e) { setErr((e as Error).message) } finally { setBusy(false) }
  }
  return (
    <View style={{ flex: 1, backgroundColor: colors.bg }}>
      <LinearGradient colors={[colors.brandDarker, colors.brand]} style={{ paddingBottom: 56, borderBottomLeftRadius: 36, borderBottomRightRadius: 36 }}>
        <SafeAreaView edges={['top']}>
          <View style={{ padding: 28, paddingTop: 36 }}>
            <View style={{ width: 54, height: 54, borderRadius: 16, backgroundColor: colors.gold, alignItems: 'center', justifyContent: 'center', marginBottom: 20 }}><Ionicons name="cube" size={28} color="#fff" /></View>
            <Text style={{ color: '#fff', fontSize: 30, fontWeight: '800', letterSpacing: -0.5 }}>StitchMate Delivery</Text>
            <Text style={{ color: '#b9c8e4', marginTop: 6, fontSize: 15 }}>Pick up. Deliver. Get it signed off.</Text>
          </View>
        </SafeAreaView>
      </LinearGradient>
      <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
        <ScrollView contentContainerStyle={{ padding: 24, marginTop: -30 }} keyboardShouldPersistTaps="handled">
          <View style={{ backgroundColor: '#fff', borderRadius: 24, padding: 22, shadowColor: '#000', shadowOpacity: 0.08, shadowRadius: 16, elevation: 4 }}>
            {err ? <Banner tone="red">{err}</Banner> : null}
            <Field label="Staff email" value={email} onChangeText={setEmail} autoCapitalize="none" keyboardType="email-address" autoComplete="email" />
            <Field label="Password" value={password} onChangeText={setPassword} secureTextEntry autoComplete="password" />
            <Button title="Sign in" onPress={go} loading={busy} disabled={!email || !password} />
          </View>
          <Text style={{ color: colors.faint, textAlign: 'center', marginTop: 18, fontSize: 12 }}>Delivery staff only. Customer details are private.</Text>
          <ServerSetting />
        </ScrollView>
      </KeyboardAvoidingView>
    </View>
  )
}

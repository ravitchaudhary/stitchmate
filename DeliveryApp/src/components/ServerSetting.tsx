import { useState } from 'react'
import { Pressable, Text, View } from 'react-native'
import { serverAddress, setServer } from '../lib/config'
import { colors } from '../lib/theme'
import { Banner, Button, Field } from './ui'

/** The server address can be changed here (for example to a local test server). Leave it empty and save to go back to the live server. */
export default function ServerSetting() {
  const [open, setOpen] = useState(false)
  const [value, setValue] = useState('')
  const [busy, setBusy] = useState(false)
  const [result, setResult] = useState<boolean | null>(null)
  const save = async () => {
    setBusy(true); setResult(null)
    try { const ok = await setServer(value); setValue(serverAddress()); setResult(ok) } finally { setBusy(false) }
  }
  if (!open) return (
    <Pressable onPress={() => { setValue(serverAddress()); setResult(null); setOpen(true) }} accessibilityRole="button" style={{ alignItems: 'center', paddingVertical: 14 }}>
      <Text style={{ color: colors.muted, fontSize: 12 }}>Server: {serverAddress()} · <Text style={{ color: colors.brand, fontWeight: '700' }}>Change</Text></Text>
    </Pressable>
  )
  return (
    <View style={{ marginVertical: 14 }}>
      {result === true && <Banner tone="green">Saved. The server answered.</Banner>}
      {result === false && <Banner tone="red">Saved, but the server did not answer. Check the address and your internet connection (on a local test server, that the PC is on and this phone is on the same Wi-Fi).</Banner>}
      <Field label="Server address" value={value} onChangeText={setValue} autoCapitalize="none" autoCorrect={false} keyboardType="url" placeholder="https://stitchmate-api.premiumasp.net" />
      <View style={{ flexDirection: 'row', gap: 10 }}>
        <Button title="Close" variant="secondary" style={{ flex: 1 }} onPress={() => setOpen(false)} />
        <Button title="Save and test" style={{ flex: 1 }} loading={busy} onPress={() => void save()} />
      </View>
    </View>
  )
}

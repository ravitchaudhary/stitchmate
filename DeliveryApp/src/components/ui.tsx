import { useContext, type ReactNode } from 'react'
import { BottomTabBarHeightContext } from '@react-navigation/bottom-tabs'
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, TextInput, View, type TextInputProps, type ViewStyle, RefreshControl, KeyboardAvoidingView, Platform } from 'react-native'
import { SafeAreaView } from 'react-native-safe-area-context'
import { LinearGradient } from 'expo-linear-gradient'
import { Ionicons } from '@expo/vector-icons'
import { colors, radius, shadow } from '../lib/theme'

export function Screen({ children, scroll = true, onRefresh, refreshing, padded = true, edges = ['top'] as ('top' | 'bottom')[] }: { children: ReactNode; scroll?: boolean; onRefresh?: () => void; refreshing?: boolean; padded?: boolean; edges?: ('top' | 'bottom')[] }) {
  // Inside the tabs the tab bar already covers the bottom inset; anywhere else the screen must.
  const inTabs = useContext(BottomTabBarHeightContext) !== undefined
  const safeEdges = inTabs || edges.includes('bottom') ? edges : [...edges, 'bottom' as const]
  const body = scroll ? (
    <ScrollView contentContainerStyle={[padded && { padding: 20 }, { paddingBottom: 40 }]} keyboardShouldPersistTaps="handled" showsVerticalScrollIndicator={false}
      refreshControl={onRefresh ? <RefreshControl refreshing={!!refreshing} onRefresh={onRefresh} tintColor={colors.brand} /> : undefined}>
      {children}
    </ScrollView>
  ) : <View style={[{ flex: 1 }, padded && { padding: 20 }]}>{children}</View>
  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: colors.bg }} edges={safeEdges}>
      <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>{body}</KeyboardAvoidingView>
    </SafeAreaView>
  )
}

export function Header({ title, subtitle, onBack, right }: { title: string; subtitle?: string; onBack?: () => void; right?: ReactNode }) {
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', marginBottom: 18 }}>
      {onBack && <Pressable onPress={onBack} hitSlop={12} style={s.back} accessibilityLabel="Go back"><Ionicons name="chevron-back" size={22} color={colors.brandDark} /></Pressable>}
      <View style={{ flex: 1 }}>
        <Text style={s.h1}>{title}</Text>
        {subtitle ? <Text style={s.sub}>{subtitle}</Text> : null}
      </View>
      {right}
    </View>
  )
}

export function Card({ children, style, onPress }: { children: ReactNode; style?: ViewStyle; onPress?: () => void }) {
  const inner = <View style={[s.card, style]}>{children}</View>
  return onPress ? <Pressable onPress={onPress} style={({ pressed }) => ({ opacity: pressed ? 0.85 : 1 })}>{inner}</Pressable> : inner
}

export function Button({ title, onPress, variant = 'primary', loading, disabled, icon, style }: { title: string; onPress: () => void; variant?: 'primary' | 'gold' | 'secondary' | 'danger' | 'ghost'; loading?: boolean; disabled?: boolean; icon?: keyof typeof Ionicons.glyphMap; style?: ViewStyle }) {
  const bg = { primary: colors.brand, gold: colors.gold, secondary: '#fff', danger: colors.red, ghost: 'transparent' }[variant]
  const fg = variant === 'secondary' || variant === 'ghost' ? colors.brand : '#fff'
  return (
    <Pressable onPress={onPress} disabled={disabled || loading} accessibilityRole="button"
      style={({ pressed }) => [s.btn, { backgroundColor: bg, opacity: disabled ? 0.45 : pressed ? 0.88 : 1 }, variant === 'secondary' && { borderWidth: 1, borderColor: colors.border }, style]}>
      {loading ? <ActivityIndicator color={fg} /> : (<>{icon && <Ionicons name={icon} size={18} color={fg} style={{ marginRight: 8 }} />}<Text style={[s.btnText, { color: fg }]}>{title}</Text></>)}
    </Pressable>
  )
}

export function Field({ label, error, ...p }: TextInputProps & { label: string; error?: string }) {
  return (
    <View style={{ marginBottom: 14 }}>
      <Text style={s.label}>{label}</Text>
      <TextInput placeholderTextColor={colors.faint} {...p} style={[s.input, error ? { borderColor: colors.red } : null, p.multiline && { height: 90, textAlignVertical: 'top' }]} />
      {error ? <Text style={{ color: colors.red, fontSize: 12, marginTop: 4 }}>{error}</Text> : null}
    </View>
  )
}

const pill = (t: string): [string, string] => {
  if (['Completed', 'Delivered', 'Verified', 'Approved', 'Succeeded', 'Accepted', 'ReadyForCollection', 'Confirmed'].includes(t)) return [colors.greenBg, colors.green]
  if (['Cancelled', 'Failed', 'Rejected'].includes(t)) return [colors.redBg, colors.red]
  if (['OnHold', 'NeedsReview', 'ReviewRequired', 'Rework', 'VerificationPending', 'Pending'].includes(t)) return [colors.amberBg, colors.amber]
  if (['Cutting', 'Stitching', 'Finishing', 'QualityCheck', 'InProgress', 'Arrived', 'EnRoute', 'OutForDelivery'].includes(t)) return [colors.violetBg, colors.violet]
  return [colors.blueBg, colors.blue]
}
export const humanize = (t?: string | null) => (t ?? '').replace(/([a-z])([A-Z])/g, '$1 $2')
export const money = (n?: number | null) => '₹' + Math.round(n ?? 0).toLocaleString('en-IN')
export const fmtDate = (s?: string | null) => s ? new Date(s.endsWith('Z') ? s : s + 'Z').toLocaleString('en-IN', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' }) : '—'

export function Pill({ status, label }: { status: string; label?: string }) {
  const [bg, fg] = pill(status)
  return <View style={{ backgroundColor: bg, paddingHorizontal: 10, paddingVertical: 4, borderRadius: 99, alignSelf: 'flex-start' }}><Text style={{ color: fg, fontSize: 12, fontWeight: '600' }}>{label ?? humanize(status)}</Text></View>
}

export function Chip({ label, selected, onPress }: { label: string; selected?: boolean; onPress: () => void }) {
  return (
    <Pressable onPress={onPress} style={[s.chip, selected && { backgroundColor: colors.brand, borderColor: colors.brand }]}>
      <Text style={{ color: selected ? '#fff' : colors.text, fontSize: 13, fontWeight: '500' }}>{label}</Text>
    </Pressable>
  )
}

export function Loading() { return <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center', padding: 60 }}><ActivityIndicator size="large" color={colors.brand} /></View> }

export function Empty({ icon = 'file-tray-outline', title, hint, action }: { icon?: keyof typeof Ionicons.glyphMap; title: string; hint?: string; action?: ReactNode }) {
  return (
    <View style={{ alignItems: 'center', padding: 32, gap: 8 }}>
      <View style={{ backgroundColor: colors.brandMid, padding: 18, borderRadius: 99 }}><Ionicons name={icon} size={28} color={colors.brand} /></View>
      <Text style={{ fontSize: 16, fontWeight: '700', color: colors.text }}>{title}</Text>
      {hint ? <Text style={{ color: colors.muted, textAlign: 'center' }}>{hint}</Text> : null}
      {action}
    </View>
  )
}

export function ErrorBox({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return <View style={{ padding: 24, alignItems: 'center', gap: 12 }}><Text style={{ color: colors.red, textAlign: 'center' }}>{message}</Text>{onRetry && <Button title="Try again" variant="secondary" onPress={onRetry} />}</View>
}

export function Banner({ tone = 'amber', children }: { tone?: 'amber' | 'red' | 'green' | 'blue'; children: ReactNode }) {
  const m = { amber: [colors.amberBg, colors.amber], red: [colors.redBg, colors.red], green: [colors.greenBg, colors.green], blue: [colors.blueBg, colors.blue] }[tone]
  return <View style={{ backgroundColor: m[0], padding: 12, borderRadius: radius.md, marginBottom: 14 }}><Text style={{ color: m[1], fontSize: 13, lineHeight: 19 }}>{children}</Text></View>
}

export function Row({ label, value, bold }: { label: string; value: ReactNode; bold?: boolean }) {
  return <View style={{ flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 5 }}><Text style={{ color: colors.muted }}>{label}</Text><Text style={{ color: colors.text, fontWeight: bold ? '700' : '500' }}>{value}</Text></View>
}

export function SectionTitle({ children, action }: { children: ReactNode; action?: ReactNode }) {
  return <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginTop: 22, marginBottom: 10 }}><Text style={{ fontSize: 17, fontWeight: '700', color: colors.brandDark }}>{children}</Text>{action}</View>
}

export function Hero({ children }: { children: ReactNode }) {
  return <LinearGradient colors={[colors.brandDark, colors.brand]} start={{ x: 0, y: 0 }} end={{ x: 1, y: 1 }} style={{ borderRadius: radius.xl, padding: 22, ...shadow }}>{children}</LinearGradient>
}

const s = StyleSheet.create({
  h1: { fontSize: 26, fontWeight: '800', color: colors.brandDark, letterSpacing: -0.4 },
  sub: { color: colors.muted, marginTop: 2 },
  back: { width: 38, height: 38, borderRadius: 19, backgroundColor: '#fff', alignItems: 'center', justifyContent: 'center', marginRight: 12, ...shadow },
  card: { backgroundColor: colors.card, borderRadius: radius.lg, padding: 16, borderWidth: 1, borderColor: colors.border, ...shadow, marginBottom: 12 },
  btn: { height: 50, borderRadius: radius.md, alignItems: 'center', justifyContent: 'center', flexDirection: 'row', paddingHorizontal: 18 },
  btnText: { fontSize: 16, fontWeight: '700' },
  label: { fontSize: 12, fontWeight: '700', color: colors.muted, marginBottom: 6, textTransform: 'uppercase', letterSpacing: 0.6 },
  input: { backgroundColor: '#fff', borderWidth: 1, borderColor: colors.border, borderRadius: radius.md, paddingHorizontal: 14, height: 48, fontSize: 16, color: colors.text },
  chip: { paddingHorizontal: 14, paddingVertical: 9, borderRadius: 99, borderWidth: 1, borderColor: colors.border, backgroundColor: '#fff', marginRight: 8, marginBottom: 8 },
})

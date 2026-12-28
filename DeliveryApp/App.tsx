import { StatusBar } from 'expo-status-bar'
import { NavigationContainer, DefaultTheme } from '@react-navigation/native'
import { SafeAreaProvider } from 'react-native-safe-area-context'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { ActivityIndicator, View } from 'react-native'
import { AuthProvider, useAuth } from './src/lib/auth'
import { colors } from './src/lib/theme'
import Navigation from './src/navigation'
import AnimatedSplash from './src/components/AnimatedSplash'
import PromoBanners from './src/components/PromoBanners'
import LoginScreen from './src/screens/LoginScreen'

const qc = new QueryClient({ defaultOptions: { queries: { staleTime: 10_000, retry: 1 } } })
const theme = { ...DefaultTheme, colors: { ...DefaultTheme.colors, background: colors.bg, primary: colors.brand } }

function Root() {
  const { user, ready } = useAuth()
  if (!ready) return <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center' }}><ActivityIndicator color={colors.brand} /></View>
  return user ? <><Navigation /><PromoBanners /></> : <LoginScreen />
}

export default function App() {
  const [splash, setSplash] = useState(true)
  return (
    <SafeAreaProvider>
      <QueryClientProvider client={qc}>
        <AuthProvider>
          <NavigationContainer theme={theme}>
            <StatusBar style="dark" />
            <Root />
            {splash && <AnimatedSplash onDone={() => setSplash(false)} />}
          </NavigationContainer>
        </AuthProvider>
      </QueryClientProvider>
    </SafeAreaProvider>
  )
}

import { useEffect, useRef } from 'react'
import { Animated, Easing, StyleSheet } from 'react-native'
import * as SplashScreen from 'expo-splash-screen'

SplashScreen.preventAutoHideAsync().catch(() => {})

/**
 * The opening screen: the StitchMate design fills the screen, fades in with a gentle settle, holds, then fades away to the app
 * (which keeps loading underneath). The system splash (same cream colour and the gold icon) is held until this is drawn.
 */
export default function AnimatedSplash({ onDone }: { onDone: () => void }) {
  const inn = useRef(new Animated.Value(0)).current
  const out = useRef(new Animated.Value(1)).current

  useEffect(() => {
    Animated.timing(inn, { toValue: 1, duration: 900, easing: Easing.out(Easing.cubic), useNativeDriver: true }).start()
    const t = setTimeout(() => Animated.timing(out, { toValue: 0, duration: 400, useNativeDriver: true }).start(() => onDone()), 2400)
    return () => clearTimeout(t)
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <Animated.View style={[StyleSheet.absoluteFill, { opacity: out, zIndex: 99, backgroundColor: '#FEF7EB', overflow: 'hidden' }]} pointerEvents="auto">
      <Animated.Image
        source={require('../../assets/splash-design.jpg')}
        resizeMode="cover"
        onLayout={() => { SplashScreen.hideAsync().catch(() => {}) }}
        style={{ width: '100%', height: '100%', opacity: inn.interpolate({ inputRange: [0, 0.5, 1], outputRange: [0, 1, 1] }), transform: [{ scale: inn.interpolate({ inputRange: [0, 1], outputRange: [1.06, 1] }) }] }}
      />
    </Animated.View>
  )
}

import Constants from 'expo-constants'
import * as SecureStore from 'expo-secure-store'

/** The live StitchMate server. Installed (release) apps talk to it unless told otherwise. */
export const PRODUCTION_URL = 'https://stitchmate-api.premiumasp.net/api/v1'

/**
 * API base URL. An address typed into the app (Server -> Change) wins; otherwise EXPO_PUBLIC_API_URL (set when
 * building an APK); otherwise, while developing in Expo Go, the PC that serves the app so a local API can be tried;
 * otherwise the live server.
 */
function resolve(): string {
  if (process.env.EXPO_PUBLIC_API_URL) return process.env.EXPO_PUBLIC_API_URL
  const host = __DEV__ ? Constants.expoConfig?.hostUri?.split(':')[0] : undefined
  if (host) return `http://${host}:5033/api/v1`
  return PRODUCTION_URL
}

const KEY = 'stitchmate.server'
const DEFAULT_URL = resolve()
export let API_URL = DEFAULT_URL

/** "192.168.1.4", "192.168.1.4:5033" and "https://api.example.com" are all accepted. */
function normalise(input: string): string {
  let v = input.trim().replace(/\/+$/, '').replace(/\/api\/v1$/i, '')
  if (!v) return DEFAULT_URL
  if (!/^https?:\/\//i.test(v)) v = `http://${v}`
  if (/^http:\/\/[^/:]+$/i.test(v)) v += ':5033'
  return `${v}/api/v1`
}

export const serverAddress = () => API_URL.replace(/\/api\/v1$/, '')

export async function loadServer(): Promise<void> {
  const saved = await SecureStore.getItemAsync(KEY).catch(() => null)
  if (saved) API_URL = saved
}

/** Saves the address (empty restores the built-in one) and reports whether the server answered. */
export async function setServer(input: string): Promise<boolean> {
  API_URL = normalise(input)
  if (API_URL === DEFAULT_URL) await SecureStore.deleteItemAsync(KEY)
  else await SecureStore.setItemAsync(KEY, API_URL)
  const abort = new AbortController()
  const timer = setTimeout(() => abort.abort(), 6000)
  try { return (await fetch(`${serverAddress()}/health`, { signal: abort.signal })).ok }
  catch { return false }
  finally { clearTimeout(timer) }
}

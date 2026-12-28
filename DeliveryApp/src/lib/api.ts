import { File } from 'expo-file-system'
import * as SecureStore from 'expo-secure-store'
import { API_URL } from './config'

export interface User { id: string; fullName: string; email: string; phone: string; role: string }
interface AuthResponse { accessToken: string; refreshToken: string; user: User }
interface Session { access: string; refresh: string; user: User }

const KEY = 'stitchmate.delivery.session'
let cache: Session | null = null
let onLogout: (() => void) | null = null
export const setLogoutHandler = (fn: () => void) => { onLogout = fn }

// Tokens live in the OS keychain/keystore, never in plain storage.
export async function loadSession(): Promise<Session | null> {
  if (cache) return cache
  const raw = await SecureStore.getItemAsync(KEY)
  cache = raw ? (JSON.parse(raw) as Session) : null
  return cache
}
export async function saveSession(r: AuthResponse) {
  cache = { access: r.accessToken, refresh: r.refreshToken, user: r.user }
  await SecureStore.setItemAsync(KEY, JSON.stringify(cache))
}
export async function clearSession() { cache = null; await SecureStore.deleteItemAsync(KEY) }

/** status 0 = no connection / timeout. `code` is the server's machine-readable reason (e.g. MEASUREMENTS_CHANGED); `extra` is the full problem body. */
export class ApiError extends Error {
  constructor(message: string, public status: number, public code?: string, public extra?: Record<string, unknown>) { super(message) }
}

export interface RequestOptions { headers?: Record<string, string>; timeoutMs?: number }

async function raw(method: string, path: string, body?: unknown, token?: string, opts?: RequestOptions) {
  const ctl = new AbortController()
  const timer = setTimeout(() => ctl.abort(), opts?.timeoutMs ?? 30_000)
  try {
    return await fetch(API_URL + path, {
      method, signal: ctl.signal,
      headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(opts?.headers ?? {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch { throw new ApiError('Cannot reach the server. Check your connection.', 0) }
  finally { clearTimeout(timer) }
}

let refreshing: Promise<string | null> | null = null
async function refresh(): Promise<string | null> {
  const s = await loadSession()
  if (!s) return null
  const res = await raw('POST', '/auth/refresh-token', { refreshToken: s.refresh })
  if (!res.ok) {
    // Only a genuine rejection ends the session. A server hiccup must not sign the tailor out (and with it lose queued work).
    if (res.status === 400 || res.status === 401 || res.status === 403) { await clearSession(); onLogout?.() }
    return null
  }
  const data = (await res.json()) as AuthResponse
  await saveSession(data)
  return data.accessToken
}

async function toError(res: Response): Promise<ApiError> {
  let msg = 'Something went wrong.'
  let code: string | undefined
  let extra: Record<string, unknown> | undefined
  try {
    const j = await res.json()
    msg = j.title ?? (j.errors ? Object.values(j.errors).flat().join(' ') : msg)
    code = j.code; extra = j
  } catch { /* ignore */ }
  if (res.status === 429) msg = 'Too many attempts. Please wait a minute.'
  return new ApiError(msg, res.status, code, extra)
}

export async function request<T>(method: string, path: string, body?: unknown, opts?: RequestOptions): Promise<T> {
  const s = await loadSession()
  let res = await raw(method, path, body, s?.access, opts)
  if (res.status === 401 && s && !path.startsWith('/auth/')) {
    refreshing ??= refresh().finally(() => { refreshing = null })
    const t = await refreshing
    if (t) res = await raw(method, path, body, t, opts)
  }
  if (!res.ok) throw await toError(res)
  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}

export const get = <T,>(p: string) => request<T>('GET', p)
export const post = <T,>(p: string, b?: unknown) => request<T>('POST', p, b ?? {})
export const put = <T,>(p: string, b?: unknown) => request<T>('PUT', p, b ?? {})
export const del = <T,>(p: string) => request<T>('DELETE', p)

export const login = async (email: string, password: string) => {
  const r = await request<AuthResponse>('POST', '/auth/staff/login', { email, password })
  if (r.user.role !== 'DeliveryAgent') throw new ApiError('This app is for delivery staff only.', 403)
  await saveSession(r); return r.user
}
export const logout = async () => {
  const s = await loadSession()
  if (s) await request('POST', '/auth/logout', { refreshToken: s.refresh }, { timeoutMs: 5000 }).catch(() => {})
  await clearSession()
}

/** Uploads a JPEG to private storage. `idempotencyKey` makes a retry after a lost response return the same attachment. */
export async function uploadPhoto(kind: 'DeliveryProof', orderId: string, uri: string, idempotencyKey?: string): Promise<{ id: string }> {
  const send = async (token?: string) => {
    const fd = new FormData()
    fd.append('kind', kind)
    fd.append('orderId', orderId)
    // Expo's fetch does not accept React Native's old { uri, name, type } file part (it throws "Unsupported FormDataPart"),
    // which looked like a lost connection and held up every action queued behind the photo. It needs something that can give bytes.
    fd.append('file', { name: 'photo.jpg', type: 'image/jpeg', bytes: () => new File(uri).bytes() } as unknown as Blob)
    const ctl = new AbortController()
    const timer = setTimeout(() => ctl.abort(), 60_000)
    try {
      return await fetch(API_URL + '/attachments', {
        method: 'POST', signal: ctl.signal, body: fd,
        headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(idempotencyKey ? { 'Idempotency-Key': idempotencyKey } : {}) },
      })
    } catch (e) {
      console.warn('Photo upload failed before reaching the server:', (e as Error).message)
      throw new ApiError('Cannot reach the server. Check your connection.', 0)
    }
    finally { clearTimeout(timer) }
  }
  const s = await loadSession()
  let res = await send(s?.access)
  if (res.status === 401 && s) {
    refreshing ??= refresh().finally(() => { refreshing = null })
    const t = await refreshing
    if (t) res = await send(t)
  }
  if (!res.ok) {
    const e = await toError(res)
    if (res.status === 413) e.message = 'That photo is too large.'
    throw e
  }
  return (await res.json()) as { id: string }
}

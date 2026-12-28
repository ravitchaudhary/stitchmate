import axios, { AxiosError } from 'axios'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5033/api/v1'

export interface AuthUser { id: string; fullName: string; email: string; phone: string; role: string; permissions?: string[] | null }
interface AuthResponse { accessToken: string; refreshToken: string; user: AuthUser }

const KEY = 'stitchmate.admin.session'
export const session = {
  get(): { access: string; refresh: string; user: AuthUser } | null {
    try { return JSON.parse(localStorage.getItem(KEY) ?? 'null') } catch { return null }
  },
  set(r: AuthResponse) { localStorage.setItem(KEY, JSON.stringify({ access: r.accessToken, refresh: r.refreshToken, user: r.user })) },
  clear() { localStorage.removeItem(KEY) },
}

export const api = axios.create({ baseURL: API_URL })

api.interceptors.request.use(cfg => {
  const s = session.get()
  if (s) cfg.headers.Authorization = `Bearer ${s.access}`
  return cfg
})

let refreshing: Promise<string | null> | null = null
async function refresh(): Promise<string | null> {
  const s = session.get()
  if (!s) return null
  try {
    const { data } = await axios.post<AuthResponse>(`${API_URL}/auth/refresh-token`, { refreshToken: s.refresh })
    session.set(data)
    return data.accessToken
  } catch { session.clear(); return null }
}

api.interceptors.response.use(r => r, async (err: AxiosError) => {
  const orig = err.config as (typeof err.config & { _retry?: boolean }) | undefined
  if (err.response?.status === 401 && orig && !orig._retry && !orig.url?.includes('/auth/')) {
    orig._retry = true
    refreshing ??= refresh().finally(() => { refreshing = null })
    const token = await refreshing
    if (token) { orig.headers.Authorization = `Bearer ${token}`; return api(orig) }
    window.dispatchEvent(new Event('stitchmate:logout'))
  }
  return Promise.reject(err)
})

export function errorMessage(e: unknown): string {
  const err = e as AxiosError<{ title?: string; errors?: Record<string, string[]> }>
  if (err.response?.data?.errors) return Object.values(err.response.data.errors).flat().join(' ')
  return err.response?.data?.title ?? (err.code === 'ERR_NETWORK' ? 'Cannot reach the server.' : 'Something went wrong.')
}

export const get = <T,>(url: string, params?: object) => api.get<T>(url, { params }).then(r => r.data)
export const post = <T,>(url: string, body?: unknown) => api.post<T>(url, body).then(r => r.data)
export const put = <T,>(url: string, body?: unknown) => api.put<T>(url, body).then(r => r.data)
export const del = <T,>(url: string) => api.delete<T>(url).then(r => r.data)

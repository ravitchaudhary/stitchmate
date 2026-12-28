import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import axios from 'axios'
import { API_URL, api, session, type AuthUser } from './api'

interface AuthCtx {
  user: AuthUser | null
  /** null until the first permission list has arrived (sessions saved before permissions existed). */
  permissions: string[] | null
  login: (email: string, password: string) => Promise<void>
  logout: () => Promise<void>
  /** True when the person's role currently holds ANY of the given permissions. */
  has: (...permissions: string[]) => boolean
  /** Role check, kept for the few places that really are about the role itself. */
  can: (...roles: string[]) => boolean
}
const Ctx = createContext<AuthCtx>(null!)
export const useAuth = () => useContext(Ctx)

// The admin web app is for back-office roles only; field staff use the mobile app.
export const WEB_ROLES = ['Admin', 'OrderManager', 'Supervisor', 'InventoryStaff', 'ProductionTailor', 'QualityChecker']

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<AuthUser | null>(() => session.get()?.user ?? null)
  const [permissions, setPermissions] = useState<string[] | null>(() => session.get()?.user.permissions ?? null)

  const logout = useCallback(async () => {
    const s = session.get()
    session.clear(); setUser(null); setPermissions(null)
    if (s) await axios.post(`${API_URL}/auth/logout`, { refreshToken: s.refresh }).catch(() => {})
  }, [])

  useEffect(() => {
    const h = () => { session.clear(); setUser(null); setPermissions(null) }
    window.addEventListener('stitchmate:logout', h)
    return () => window.removeEventListener('stitchmate:logout', h)
  }, [])

  // Permissions are changed by admins at any time and apply on the server within seconds, so keep the menu and buttons in step.
  useEffect(() => {
    if (!user) return
    let alive = true
    const load = () => api.get<{ role: string; permissions: string[] }>('/admin/access/me')
      .then(r => { if (!alive) return; setPermissions(r.data.permissions); if (r.data.role !== user.role) window.dispatchEvent(new Event('stitchmate:logout')) })
      .catch(e => { if (alive && e?.response?.status === 403) setPermissions([]) })
    load()
    const t = setInterval(load, 30_000)
    const onFocus = () => load()
    window.addEventListener('focus', onFocus)
    return () => { alive = false; clearInterval(t); window.removeEventListener('focus', onFocus) }
  }, [user])

  const value = useMemo<AuthCtx>(() => ({
    user, logout, permissions,
    login: async (email, password) => {
      const { data } = await axios.post(`${API_URL}/auth/staff/login`, { email, password })
      if (!WEB_ROLES.includes(data.user.role)) throw new Error('role')
      session.set(data); setUser(data.user); setPermissions(data.user.permissions ?? null)
    },
    has: (...p) => !!user && !!permissions && (p.length === 0 || p.some(x => permissions.includes(x))),
    can: (...roles) => !!user && (roles.length === 0 || roles.includes(user.role)),
  }), [user, logout, permissions])

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>
}

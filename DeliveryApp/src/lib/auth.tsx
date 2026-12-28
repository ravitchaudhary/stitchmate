import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import * as api from './api'
import { loadServer } from './config'

interface Ctx { user: api.User | null; ready: boolean; signIn: (e: string, p: string) => Promise<void>; signOut: () => Promise<void> }
const C = createContext<Ctx>(null!)
export const useAuth = () => useContext(C)

export function AuthProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient()
  const [user, setUser] = useState<api.User | null>(null)
  const [ready, setReady] = useState(false)
  useEffect(() => {
    api.setLogoutHandler(() => { qc.clear(); setUser(null) })
    loadServer().then(api.loadSession).then(s => { setUser(s?.user ?? null); setReady(true) })
  }, [qc])
  // Customer names and addresses must not linger for the next person who uses the phone.
  const signOut = useCallback(async () => { await api.logout(); qc.clear(); setUser(null) }, [qc])
  const value = useMemo<Ctx>(() => ({ user, ready, signOut, signIn: async (e, p) => setUser(await api.login(e, p)) }), [user, ready, signOut])
  return <C.Provider value={value}>{children}</C.Provider>
}

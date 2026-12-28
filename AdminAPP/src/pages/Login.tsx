import { useState, type FormEvent } from 'react'
import { Navigate } from 'react-router-dom'
import { Scissors, Ruler, ShieldCheck, PackageCheck } from 'lucide-react'
import { useAuth } from '../lib/auth'
import { API_URL } from '../lib/api'
import { Button, Field, Input } from '../components/ui'

export default function Login() {
  const { user, login } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  if (user) return <Navigate to="/" replace />

  const submit = async (e: FormEvent) => {
    e.preventDefault(); setBusy(true); setError('')
    try { await login(email, password) }
    catch (err) {
      const status = (err as { response?: { status?: number } }).response?.status
      if ((err as Error).message === 'role') setError('This account must use the Assistant Tailor mobile app.')
      else if (status === 429) setError('Too many sign-in attempts. Please wait a minute and try again.')
      else if (status === undefined) setError(`Cannot reach the server. This page is at ${window.location.origin} and calls ${API_URL}. If the browser console says "CORS", the server must be set to allow exactly this page address.`)
      else setError('Invalid email or password.')
    }
    finally { setBusy(false) }
  }

  return (
    <div className="grid min-h-full lg:grid-cols-[1.1fr_1fr]">
      <div className="relative hidden overflow-hidden bg-brand-950 p-14 text-white lg:flex lg:flex-col lg:justify-between">
        <div className="absolute -right-32 -top-32 h-96 w-96 rounded-full bg-brand-700/30 blur-3xl" />
        <div className="absolute -bottom-24 -left-24 h-96 w-96 rounded-full bg-gold-500/20 blur-3xl" />
        <div className="relative flex items-center gap-3">
          <div className="grid h-11 w-11 place-items-center rounded-xl bg-gradient-to-br from-gold-400 to-gold-600"><Scissors className="h-6 w-6" /></div>
          <span className="font-display text-2xl font-semibold">StitchMate</span>
        </div>
        <div className="relative max-w-lg">
          <h1 className="font-display text-5xl font-semibold leading-tight">Made to measure,<br /><span className="text-gold-400">managed with precision.</span></h1>
          <p className="mt-5 text-lg text-brand-200">One console for orders, field measurement, fabric, production and delivery.</p>
          <ul className="mt-10 space-y-4 text-brand-100">
            {[[Ruler, 'Versioned, auditable measurements'], [PackageCheck, 'Fabric stock & consumption rules'], [ShieldCheck, 'Role-based access on every API']].map(([I, t], i) => {
              const Icon = I as typeof Ruler
              return <li key={i} className="flex items-center gap-3"><span className="grid h-9 w-9 place-items-center rounded-lg bg-white/10"><Icon className="h-[18px] w-[18px]" /></span>{t as string}</li>
            })}
          </ul>
        </div>
        <p className="relative text-sm text-brand-400">© {new Date().getFullYear()} StitchMate</p>
      </div>

      <div className="flex items-center justify-center bg-white p-8">
        <form onSubmit={submit} className="fade-in w-full max-w-sm space-y-5">
          <div>
            <h2 className="font-display text-3xl font-semibold text-brand-900">Welcome back</h2>
            <p className="mt-1 text-sm text-slate-500">Sign in to the admin console.</p>
          </div>
          {error && <div role="alert" className="rounded-lg bg-rose-50 px-4 py-3 text-sm text-rose-700 ring-1 ring-rose-200">{error}</div>}
          <Field label="Email"><Input type="email" required autoFocus autoComplete="username" value={email} onChange={e => setEmail(e.target.value)} placeholder="you@company.com" /></Field>
          <Field label="Password"><Input type="password" required autoComplete="current-password" value={password} onChange={e => setPassword(e.target.value)} placeholder="••••••••" /></Field>
          <Button type="submit" variant="primary" className="w-full !py-2.5" loading={busy}>Sign in</Button>
        </form>
      </div>
    </div>
  )
}

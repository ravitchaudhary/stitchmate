import { useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { get } from '../lib/api'
import { Scissors, LogOut, Menu, X } from 'lucide-react'
import clsx from 'clsx'
import { useAuth } from '../lib/auth'
import { humanize } from '../lib/format'
import { nav } from '../lib/nav'
import { useFeatures } from '../lib/features'
import BannerPopup from './BannerPopup'

export default function Layout() {
  const { user, logout, has } = useAuth()
  const features = useFeatures()
  const [open, setOpen] = useState(false)
  const { data: unread } = useQuery({ queryKey: ['unread'], queryFn: () => get<{ count: number }>('/notifications/unread-count'), refetchInterval: 30_000 })

  const sidebar = (
    <div className="flex h-full flex-col bg-brand-950 text-brand-100">
      <div className="flex items-center gap-3 px-6 py-6">
        <div className="grid h-10 w-10 place-items-center rounded-xl bg-gradient-to-br from-gold-400 to-gold-600 text-white shadow-lg"><Scissors className="h-5 w-5" /></div>
        <div>
          <p className="font-display text-lg font-semibold leading-none text-white">StitchMate</p>
          <p className="mt-1 text-[11px] uppercase tracking-[0.18em] text-brand-300">Admin Console</p>
        </div>
      </div>
      <nav className="scroll-thin flex-1 space-y-6 overflow-y-auto px-3 pb-6">
        {nav.map(g => {
          const items = g.items.filter(i => (i.perm.length === 0 || has(...i.perm)) && (!i.feature || !!features.data?.[i.feature]))
          if (!items.length) return null
          return (
            <div key={g.group}>
              <p className="px-3 pb-2 text-[11px] font-semibold uppercase tracking-[0.14em] text-brand-400/80">{g.group}</p>
              <ul className="space-y-0.5">
                {items.map(i => (
                  <li key={i.to}>
                    <NavLink to={i.to} end={i.to === '/'} onClick={() => setOpen(false)}
                      className={({ isActive }) => clsx('group flex items-center gap-3 rounded-lg px-3 py-2.5 text-sm font-medium transition',
                        isActive ? 'bg-white/10 text-white shadow-inner ring-1 ring-white/10' : 'text-brand-200 hover:bg-white/5 hover:text-white')}>
                      <i.icon className="h-[18px] w-[18px] opacity-80" />{i.label}
                      {i.to === '/notifications' && (unread?.count ?? 0) > 0 && <span className="ml-auto rounded-full bg-gold-500 px-2 py-0.5 text-[11px] font-semibold text-white">{unread!.count}</span>}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
          )
        })}
      </nav>
      <div className="border-t border-white/10 p-4">
        <div className="flex items-center gap-3">
          <div className="grid h-9 w-9 place-items-center rounded-full bg-brand-700 text-sm font-semibold text-white">{user?.fullName.split(' ').map(s => s[0]).slice(0, 2).join('')}</div>
          <div className="min-w-0 flex-1">
            <p className="truncate text-sm font-medium text-white">{user?.fullName}</p>
            <p className="truncate text-xs text-brand-300">{humanize(user?.role)}</p>
          </div>
          <button onClick={logout} className="rounded-lg p-2 text-brand-300 transition hover:bg-white/10 hover:text-white" title="Sign out" aria-label="Sign out"><LogOut className="h-4 w-4" /></button>
        </div>
      </div>
    </div>
  )

  return (
    <div className="flex h-full">
      <aside className="hidden w-64 shrink-0 lg:block print:hidden">{sidebar}</aside>
      {open && (
        <div className="fixed inset-0 z-40 lg:hidden">
          <div className="absolute inset-0 bg-brand-950/60" onClick={() => setOpen(false)} />
          <aside className="absolute inset-y-0 left-0 w-72 shadow-pop">{sidebar}</aside>
        </div>
      )}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex items-center gap-3 border-b border-slate-200 bg-white px-4 py-3 lg:hidden print:hidden">
          <button className="btn btn-ghost !p-2" onClick={() => setOpen(o => !o)} aria-label="Menu">{open ? <X className="h-5 w-5" /> : <Menu className="h-5 w-5" />}</button>
          <span className="font-display text-lg font-semibold text-brand-900">StitchMate</span>
        </header>
        <main className="scroll-thin flex-1 overflow-y-auto"><BannerPopup /><div className="mx-auto max-w-7xl p-5 lg:p-8"><Outlet /></div></main>
      </div>
    </div>
  )
}

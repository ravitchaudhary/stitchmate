import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Bell, Lock, MessageSquare, RotateCcw, Scissors, Search, Send } from 'lucide-react'
import clsx from 'clsx'
import { get, post, put, api } from '../lib/api'
import { useAction } from '../lib/hooks'
import { dateTime } from '../lib/format'
import { Badge, Button, Card, Field, Input, Loading, PageHeader, Textarea } from '../components/ui'

interface TVar { name: string; description: string; example: string }
interface Tpl {
  key: string; name: string; description: string; audience: string; title: string; body: string; defaultTitle: string; defaultBody: string
  isEnabled: boolean; smsAvailable: boolean; smsEnabled: boolean; smsText: string | null; smsProviderKey: string | null; isCustomised: boolean
  variables: TVar[]; sent7d: number; changedAtUtc: string | null
}

const render = (text: string, vars: TVar[]) => text.replace(/\{([A-Za-z_]+)\}/g, (m, k) => vars.find(v => v.name === k)?.example ?? m)

/** Mirrors the server's rules for instant feedback; the server remains the authority. */
function check(t: { title: string; body: string }, vars: TVar[]): string | null {
  const title = t.title.trim(), body = t.body.trim()
  if (title.length < 3 || title.length > 65) return 'The title must be 3–65 characters.'
  if (body.length < 5 || body.length > 240) return 'The message must be 5–240 characters.'
  for (const s of [title, body]) {
    if (/[<>]/.test(s)) return 'Use plain text only (no < or >).'
    if (/₹|\bINR\b|\bRs\.?\s*\d|\bUSD\b|\$\s*\d/.test(s)) return 'Do not put amounts in a notification: push and SMS text must stay free of payment details.'
    for (const m of s.matchAll(/\{([A-Za-z_]+)\}/g)) if (!vars.some(v => v.name === m[1])) return `{${m[1]}} is not available here. You can use: ${vars.map(v => `{${v.name}}`).join(', ')}.`
    if (/[{}]/.test(s.replace(/\{[A-Za-z_]+\}/g, ''))) return 'Unmatched { or } — placeholders look like {order}.'
  }
  return null
}

function Phone({ title, body }: { title: string; body: string }) {
  return (
    <div className="mx-auto w-full max-w-sm rounded-[28px] bg-slate-900 p-3 shadow-pop">
      <div className="rounded-[20px] bg-gradient-to-b from-brand-800 to-brand-950 px-3 pb-8 pt-4">
        <p className="mb-3 text-center text-[11px] font-medium uppercase tracking-[0.2em] text-brand-300">Lock screen</p>
        <div className="rounded-2xl bg-white/95 p-3 shadow-lg backdrop-blur">
          <div className="mb-1.5 flex items-center gap-2 text-[11px] text-slate-500"><span className="grid h-5 w-5 place-items-center rounded-md bg-gradient-to-br from-gold-400 to-gold-600 text-white"><Scissors className="h-3 w-3" /></span><span className="font-semibold">StitchMate</span><span>· now</span></div>
          <p className="text-sm font-semibold text-slate-900">{title || '—'}</p>
          <p className="mt-0.5 text-sm leading-snug text-slate-600">{body || '—'}</p>
        </div>
      </div>
    </div>
  )
}

export default function NotificationTemplates() {
  const { data, isLoading } = useQuery({ queryKey: ['templates'], queryFn: () => get<Tpl[]>('/admin/notification-templates') })
  const [sel, setSel] = useState<string | null>(null)
  const [q, setQ] = useState('')
  const [draft, setDraft] = useState<{ title: string; body: string; isEnabled: boolean; smsEnabled: boolean } | null>(null)
  const [focus, setFocus] = useState<'title' | 'body'>('body')
  const titleRef = useRef<HTMLInputElement>(null)
  const bodyRef = useRef<HTMLTextAreaElement>(null)

  const tpl = data?.find(t => t.key === sel) ?? null
  useEffect(() => { if (data && !sel) setSel(data[0]?.key ?? null) }, [data, sel])
  useEffect(() => { if (tpl) setDraft({ title: tpl.title, body: tpl.body, isEnabled: tpl.isEnabled, smsEnabled: tpl.smsEnabled }) }, [tpl?.key, tpl?.title, tpl?.body, tpl?.isEnabled, tpl?.smsEnabled]) // eslint-disable-line react-hooks/exhaustive-deps

  const dirty = !!(tpl && draft && (draft.title !== tpl.title || draft.body !== tpl.body || draft.isEnabled !== tpl.isEnabled || draft.smsEnabled !== tpl.smsEnabled))
  const problem = tpl && draft ? check(draft, tpl.variables) : null

  const groups = useMemo(() => {
    const items = (data ?? []).filter(t => !q || `${t.name} ${t.title} ${t.key}`.toLowerCase().includes(q.toLowerCase()))
    return items.reduce<Record<string, Tpl[]>>((a, t) => ((a[t.audience] ??= []).push(t), a), {})
  }, [data, q])

  const inv = [['templates'], ['audit']]
  const save = useAction(() => put<Tpl>(`/admin/notification-templates/${tpl!.key}`, draft), { success: 'Template saved', invalidate: inv })
  const reset = useAction(() => api.delete<Tpl>(`/admin/notification-templates/${tpl!.key}`).then(r => r.data), { success: 'Restored the built-in wording', invalidate: inv })
  const test = useAction(() => post<{ title: string; body: string }>(`/admin/notification-templates/${tpl!.key}/test`), { success: 'Test sent to your inbox (and your phone if it has the app)', invalidate: [['notifications'], ['unread']] })

  const choose = (key: string) => { if (dirty && !confirm('Discard your unsaved changes?')) return; setSel(key) }
  const insert = (name: string) => {
    if (!draft) return
    const el = focus === 'title' ? titleRef.current : bodyRef.current
    const field = focus
    const start = el?.selectionStart ?? draft[field].length, end = el?.selectionEnd ?? start
    const next = `${draft[field].slice(0, start)}{${name}}${draft[field].slice(end)}`
    setDraft({ ...draft, [field]: next })
    setTimeout(() => { el?.focus(); el?.setSelectionRange(start + name.length + 2, start + name.length + 2) })
  }

  if (isLoading || !data) return <Loading />
  return (
    <>
      <PageHeader title="Notification templates" subtitle="Change the wording of the messages customers, tailors and your team receive, or switch individual notifications off. Changes apply within seconds and are recorded in the audit log." />
      <div className="grid gap-6 lg:grid-cols-[320px_1fr]">
        <div className="space-y-4">
          <div className="relative"><Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-400" /><Input className="!pl-9" placeholder="Find a notification…" value={q} onChange={e => setQ(e.target.value)} /></div>
          {Object.entries(groups).map(([aud, items]) => (
            <div key={aud}>
              <p className="mb-1.5 px-2 text-[11px] font-semibold uppercase tracking-[0.14em] text-slate-400">{aud}</p>
              <ul className="space-y-1">
                {items.map(t => (
                  <li key={t.key}>
                    <button onClick={() => choose(t.key)} className={clsx('w-full rounded-xl border px-3 py-2.5 text-left transition', sel === t.key ? 'border-brand-500 bg-brand-50 shadow-sm' : 'border-slate-200 bg-white hover:bg-slate-50')}>
                      <span className="flex items-center justify-between gap-2"><span className="text-sm font-medium text-slate-800">{t.name}</span>{!t.isEnabled ? <Badge tone="red">Off</Badge> : t.isCustomised ? <Badge tone="amber">Customised</Badge> : null}</span>
                      <span className="mt-0.5 flex items-center gap-3 text-xs text-slate-400"><span className="inline-flex items-center gap-1"><Bell className="h-3 w-3" />{t.sent7d} this week</span>{t.smsAvailable && <span className={clsx('inline-flex items-center gap-1', !t.smsEnabled && 'line-through')}><MessageSquare className="h-3 w-3" />SMS</span>}</span>
                    </button>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </div>

        {tpl && draft && (
          <div className="min-w-0 space-y-6">
            <Card>
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div><h2 className="font-display text-lg font-semibold text-brand-900">{tpl.name}</h2><p className="text-sm text-slate-500">{tpl.description}</p></div>
                <div className="flex gap-2"><Badge tone="blue">{tpl.audience}</Badge><Badge>{tpl.sent7d} sent in 7 days</Badge></div>
              </div>
              {tpl.changedAtUtc && <p className="mt-2 text-xs text-slate-400">Last customised {dateTime(tpl.changedAtUtc)}</p>}
            </Card>

            <div className="grid gap-6 xl:grid-cols-[1fr_340px]">
              <Card title="Wording">
                <div className="space-y-4">
                  <Field label="Title"><Input ref={titleRef} value={draft.title} onFocus={() => setFocus('title')} onChange={e => setDraft({ ...draft, title: e.target.value })} /><span className={clsx('mt-1 block text-right text-xs', draft.title.trim().length > 65 ? 'text-rose-600' : 'text-slate-400')}>{draft.title.trim().length}/65</span></Field>
                  <Field label="Message"><Textarea ref={bodyRef} rows={4} value={draft.body} onFocus={() => setFocus('body')} onChange={e => setDraft({ ...draft, body: e.target.value })} /><span className={clsx('mt-1 block text-right text-xs', draft.body.trim().length > 240 ? 'text-rose-600' : 'text-slate-400')}>{draft.body.trim().length}/240</span></Field>
                  <div>
                    <p className="label">Insert a placeholder into the {focus}</p>
                    <div className="flex flex-wrap gap-2">
                      {tpl.variables.map(v => <button key={v.name} type="button" onClick={() => insert(v.name)} title={`${v.description} — e.g. ${v.example}`} className="rounded-full border border-brand-200 bg-brand-50 px-3 py-1 font-mono text-xs text-brand-700 transition hover:bg-brand-100">{`{${v.name}}`}</button>)}
                    </div>
                    <p className="mt-2 text-xs text-slate-400">{tpl.variables.map(v => `{${v.name}} = ${v.description.toLowerCase()}`).join(' · ')}</p>
                  </div>
                  {problem && <div role="alert" className="rounded-lg bg-rose-50 px-4 py-2.5 text-sm text-rose-700 ring-1 ring-rose-200">{problem}</div>}
                  {tpl.isCustomised && <p className="text-xs text-slate-400">Built-in wording: <i>{tpl.defaultTitle}</i> — {tpl.defaultBody}</p>}
                </div>
              </Card>

              <div className="space-y-4">
                <Card title="Preview"><Phone title={render(draft.title, tpl.variables)} body={render(draft.body, tpl.variables)} /><p className="mt-3 text-center text-xs text-slate-400">Shown with sample values. The same text appears in the app’s notification inbox.</p></Card>
              </div>
            </div>

            <Card title="Delivery">
              <div className="space-y-4">
                <label className="flex cursor-pointer items-start justify-between gap-4">
                  <span><span className="block text-sm font-semibold text-slate-800">Send this notification</span><span className="text-sm text-slate-500">When off, nothing is sent for this event (the underlying action still happens).</span></span>
                  <input type="checkbox" className="mt-1 h-5 w-5" checked={draft.isEnabled} onChange={e => setDraft({ ...draft, isEnabled: e.target.checked })} />
                </label>
                {tpl.smsAvailable ? (
                  <>
                    <label className={clsx('flex cursor-pointer items-start justify-between gap-4', !draft.isEnabled && 'opacity-50')}>
                      <span><span className="block text-sm font-semibold text-slate-800">Also send an SMS</span><span className="text-sm text-slate-500">Customers can still opt out of SMS in their app, and SMS has its own master switch in Settings.</span></span>
                      <input type="checkbox" className="mt-1 h-5 w-5" checked={draft.smsEnabled} disabled={!draft.isEnabled} onChange={e => setDraft({ ...draft, smsEnabled: e.target.checked })} />
                    </label>
                    <div className="rounded-xl bg-slate-50 p-4">
                      <p className="mb-1 flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-slate-500"><Lock className="h-3.5 w-3.5" />SMS wording (fixed)</p>
                      <p className="text-sm text-slate-700">{render(tpl.smsText ?? '', tpl.variables)}</p>
                      <p className="mt-2 text-xs text-slate-400">SMS text must match the template approved by your SMS provider (India DLT rules), so it cannot be edited here. To change it, register a new template with the provider and update <code>{tpl.smsProviderKey}</code> in the API configuration.</p>
                    </div>
                  </>
                ) : <p className="text-sm text-slate-400">This notification is app-only (push and in-app inbox); there is no SMS for this event.</p>}
              </div>
            </Card>

            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex gap-2">
                <Button onClick={() => test.mutate()} loading={test.isPending} disabled={dirty}><Send className="h-4 w-4" />Send a test to me</Button>
                {tpl.isCustomised && <Button onClick={() => confirm('Restore the built-in wording and switches for this notification?') && reset.mutate()} loading={reset.isPending}><RotateCcw className="h-4 w-4" />Reset to default</Button>}
              </div>
              <div className="flex gap-2">
                <Button disabled={!dirty} onClick={() => setDraft({ title: tpl.title, body: tpl.body, isEnabled: tpl.isEnabled, smsEnabled: tpl.smsEnabled })}>Discard changes</Button>
                <Button variant="primary" disabled={!dirty || !!problem} loading={save.isPending} onClick={() => save.mutate()}>Save changes</Button>
              </div>
            </div>
            {dirty && <p className="text-right text-xs text-slate-400">Save your changes to send a test.</p>}
          </div>
        )}
      </div>
    </>
  )
}

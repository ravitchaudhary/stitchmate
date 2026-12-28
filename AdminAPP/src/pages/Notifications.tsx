import { useNavigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Bell, CalendarCheck, ClipboardCheck, CreditCard, FileText, Package, Ruler, ShoppingBag } from 'lucide-react'
import clsx from 'clsx'
import { get, post } from '../lib/api'
import { useAction } from '../lib/hooks'
import { dateTime } from '../lib/format'
import { Button, Card, Empty, Loading, PageHeader } from '../components/ui'

interface N { id: string; type: string; title: string; body: string; dataJson: string | null; createdAtUtc: string; isRead: boolean; channels?: string | null }
const icons: Record<string, typeof Bell> = { VisitAssigned: CalendarCheck, VisitUpdate: CalendarCheck, MeasurementVerified: Ruler, ReviewRequired: ClipboardCheck, QuotationReady: FileText, PaymentUpdate: CreditCard, OrderUpdate: ShoppingBag, FabricReceipt: Package }

export default function Notifications() {
  const nav = useNavigate()
  const { data, isLoading } = useQuery({ queryKey: ['notifications'], queryFn: () => get<{ items: N[] }>('/notifications', { pageSize: 50 }), refetchInterval: 30_000 })
  const inv = [['notifications'], ['unread']]
  const read = useAction((id: string) => post(`/notifications/${id}/read`), { invalidate: inv })
  const readAll = useAction(() => post('/notifications/read-all'), { success: 'All marked as read', invalidate: inv })

  const open = (n: N) => {
    if (!n.isRead) read.mutate(n.id)
    const d = n.dataJson ? (JSON.parse(n.dataJson) as Record<string, string>) : {}
    if (d.orderId) nav(`/orders/${d.orderId}`)
  }
  const unread = data?.items.filter(n => !n.isRead).length ?? 0

  return (
    <>
      <PageHeader title="Notifications" subtitle="Alerts that need your attention: failed visits, measurement reviews and more." actions={unread > 0 && <Button onClick={() => readAll.mutate()} loading={readAll.isPending}>Mark all as read</Button>} />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : !data.items.length ? <Empty title="You're all caught up" hint="New alerts will show up here." /> : (
          <ul className="divide-y divide-slate-100">
            {data.items.map(n => {
              const Icon = icons[n.type] ?? Bell
              return (
                <li key={n.id}>
                  <button onClick={() => open(n)} className={clsx('flex w-full items-start gap-4 px-5 py-4 text-left transition hover:bg-brand-50/50', !n.isRead && 'bg-brand-50/60')}>
                    <span className={clsx('grid h-10 w-10 shrink-0 place-items-center rounded-full', n.isRead ? 'bg-slate-100 text-slate-500' : 'bg-white text-brand-700 ring-1 ring-brand-200')}><Icon className="h-[18px] w-[18px]" /></span>
                    <span className="min-w-0 flex-1">
                      <span className="flex items-center gap-2"><b className={clsx('text-sm', n.isRead ? 'font-medium text-slate-700' : 'text-slate-900')}>{n.title}</b>{!n.isRead && <span className="h-2 w-2 rounded-full bg-gold-500" />}</span>
                      <span className="mt-0.5 block text-sm text-slate-500">{n.body}</span>
                    </span>
                    <span className="shrink-0 text-right text-xs text-slate-400">{dateTime(n.createdAtUtc)}{n.channels && <span className="block">via {n.channels.split(',').map(c => c === 'inapp' ? 'inbox' : c === 'sms' ? 'SMS' : c).join(', ')}</span>}</span>
                  </button>
                </li>
              )
            })}
          </ul>
        )}
      </Card>
    </>
  )
}

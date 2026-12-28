import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { MapPin, Shirt } from 'lucide-react'
import { get } from '../lib/api'
import { dateTime, humanize } from '../lib/format'
import { Badge, Card, DataTable, Loading, PageHeader, Select, StatusBadge, Tabs } from '../components/ui'
import type { TailorT } from '../lib/types'

interface Visit {
  id: string; orderId: string; orderNumber: string; customerName: string; city: string | null; addressLine: string | null; status: string
  scheduledStartUtc: string; scheduledEndUtc: string; garments: string[]; expectsFabricPickup: boolean; assistantTailorName: string | null
}

export default function Visits() {
  const nav = useNavigate()
  const [tab, setTab] = useState<'board' | 'team'>('board')
  const [status, setStatus] = useState('')
  const { data, isLoading } = useQuery({ queryKey: ['visits', status], queryFn: () => get<Visit[]>('/admin/visits', { status: status || undefined }) })
  const { data: team } = useQuery({ queryKey: ['tailors-today'], queryFn: () => get<TailorT[]>('/admin/tailors') })

  return (
    <>
      <PageHeader title="Field visits" subtitle="Assistant Tailor visits for measurement verification and fabric pickup. Assign new visits from an order." />
      <Tabs value={tab} onChange={setTab} tabs={[{ id: 'board', label: 'Visit board', count: data?.length }, { id: 'team', label: 'Field team' }]} />
      {tab === 'board' ? (
        <Card pad={false}>
          <div className="border-b border-slate-100 p-4">
            <Select className="!w-56" value={status} onChange={e => setStatus(e.target.value)} aria-label="Status filter">
              <option value="">All statuses</option>
              {['Assigned', 'Accepted', 'EnRoute', 'Arrived', 'InProgress', 'Completed', 'Rescheduled', 'Failed'].map(s => <option key={s} value={s}>{humanize(s)}</option>)}
            </Select>
          </div>
          {isLoading || !data ? <Loading /> : (
            <DataTable rows={data} rowKey={v => v.id} onRowClick={v => nav(`/orders/${v.orderId}`)} columns={[
              { header: 'When', cell: v => <div><p className="font-medium">{dateTime(v.scheduledStartUtc)}</p></div> },
              { header: 'Order', cell: v => <span className="font-semibold text-brand-700">{v.orderNumber}</span> },
              { header: 'Customer', cell: v => <div><p>{v.customerName}</p>{v.city && <p className="flex items-center gap-1 text-xs text-slate-400"><MapPin className="h-3 w-3" />{v.addressLine}, {v.city}</p>}</div> },
              { header: 'Garments', cell: v => <span className="inline-flex items-center gap-1.5"><Shirt className="h-3.5 w-3.5 text-slate-400" />{v.garments.join(', ')}</span> },
              { header: 'Tailor', cell: v => v.assistantTailorName },
              { header: 'Fabric pickup', cell: v => v.expectsFabricPickup ? <Badge tone="blue">Yes</Badge> : <span className="text-slate-400">—</span> },
              { header: 'Status', cell: v => <StatusBadge status={v.status} /> },
            ]} />
          )}
        </Card>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {team?.map(t => (
            <Card key={t.id}>
              <div className="flex items-center gap-4">
                <div className="grid h-12 w-12 place-items-center rounded-full bg-brand-100 font-semibold text-brand-700">{t.fullName.split(' ').map(s => s[0]).join('')}</div>
                <div className="flex-1">
                  <p className="font-semibold">{t.fullName}</p>
                  <p className="text-xs text-slate-500">{t.serviceArea ?? 'All areas'}</p>
                </div>
                <Badge tone={t.isAvailable ? 'green' : 'slate'}>{t.isAvailable ? 'Available' : 'Off duty'}</Badge>
              </div>
              <div className="mt-4">
                <div className="mb-1 flex justify-between text-xs text-slate-500"><span>Today's load</span><span>{t.todayVisits} / {t.maxDailyVisits}</span></div>
                <div className="h-2 rounded-full bg-slate-100"><div className="h-2 rounded-full bg-gold-500" style={{ width: `${Math.min(100, (t.todayVisits / t.maxDailyVisits) * 100)}%` }} /></div>
              </div>
            </Card>
          ))}
        </div>
      )}
    </>
  )
}

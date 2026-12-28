import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAction } from '../lib/hooks'
import { money } from '../lib/format'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select } from '../components/ui'
import { useLocations } from './Locations'

interface Area { id: string; name: string; countryId: string | null; stateId: string | null; districtId: string | null; cityId: string | null; postalCodes: string | null; visitFee: number; deliveryFee: number; minDepositPercent: number | null; discountPercent: number; isActive: boolean }
const EMPTY = { name: '', countryId: '', stateId: '', districtId: '', cityId: '', postalCodes: '', visitFee: 0, deliveryFee: 0, minDepositPercent: '' as number | '', discountPercent: 0, isActive: true }

export default function ServiceAreas() {
  const { data, isLoading } = useQuery({ queryKey: ['areas'], queryFn: () => get<Area[]>('/admin/service-areas') })
  const [edit, setEdit] = useState<Area | 'new' | null>(null)
  const [f, setF] = useState(EMPTY)
  const countries = useLocations('countries')
  const states = useLocations('states', f.countryId, !!f.countryId)
  const districts = useLocations('districts', f.stateId, !!f.stateId)
  const cities = useLocations('cities', f.districtId, !!f.districtId)
  const allCities = useLocations('cities'), allDistricts = useLocations('districts'), allStates = useLocations('states')
  const open = (a: Area | 'new') => { setEdit(a); setF(a === 'new' ? EMPTY : { name: a.name, countryId: a.countryId ?? '', stateId: a.stateId ?? '', districtId: a.districtId ?? '', cityId: a.cityId ?? '', postalCodes: a.postalCodes ?? '', visitFee: a.visitFee, deliveryFee: a.deliveryFee, minDepositPercent: a.minDepositPercent ?? '', discountPercent: a.discountPercent, isActive: a.isActive }) }
  const nm = (list: { id: string; name: string }[] | undefined, id: string | null) => list?.find(x => x.id === id)?.name
  const save = useAction(() => { const body = { ...f, countryId: f.countryId || null, stateId: f.stateId || null, districtId: f.districtId || null, cityId: f.cityId || null, minDepositPercent: f.minDepositPercent === '' ? null : f.minDepositPercent }; return edit === 'new' ? post('/admin/service-areas', body) : put(`/admin/service-areas/${(edit as Area).id}`, body) }, { success: 'Saved', invalidate: [['areas']], onDone: () => setEdit(null) })
  return (
    <>
      <PageHeader title="Service areas" subtitle="Where we serve: pincodes by country, state, district and city, with the visit and delivery fees added to an order's price." actions={<Button variant="primary" onClick={() => open('new')}><Plus className="h-4 w-4" />New area</Button>} />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : <DataTable rows={data} rowKey={a => a.id} columns={[
          { header: 'Area', cell: a => <span className="font-medium">{a.name}</span> },
          { header: 'Location', cell: a => <span className="text-slate-500">{[nm(allCities.data, a.cityId), nm(allDistricts.data, a.districtId), nm(allStates.data, a.stateId)].filter(Boolean).join(', ') || <span className="text-amber-600">Not set</span>}</span> }, { header: 'Postal codes', cell: a => <span className="text-slate-500">{a.postalCodes}</span> },
          { header: 'Visit fee', cell: a => money(a.visitFee) }, { header: 'Delivery fee', cell: a => money(a.deliveryFee) },
          { header: 'Min. deposit', cell: a => a.minDepositPercent == null ? <span className="text-slate-400">Default</span> : `${a.minDepositPercent}%` }, { header: 'Discount', cell: a => a.discountPercent > 0 ? `${a.discountPercent}%` : <span className="text-slate-400">None</span> },
          { header: 'Status', cell: a => <Badge tone={a.isActive ? 'green' : 'slate'}>{a.isActive ? 'Active' : 'Inactive'}</Badge> },
          { header: '', cell: a => <Button size="sm" variant="ghost" onClick={() => open(a)}><Pencil className="h-3.5 w-3.5" />Edit</Button> },
        ]} />}
      </Card>
      <Modal open={!!edit} title={edit === 'new' ? 'New service area' : 'Edit service area'} onClose={() => setEdit(null)} footer={<><Button onClick={() => setEdit(null)}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.name || !f.countryId || !f.stateId || !f.districtId || !f.cityId || !f.postalCodes.trim()} onClick={() => save.mutate()}>Save</Button></>}>
        <Field label="Name"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Country"><Select value={f.countryId} onChange={e => setF({ ...f, countryId: e.target.value, stateId: '', districtId: '', cityId: '' })}><option value="">Select…</option>{countries.data?.filter(x => x.isActive || x.id === f.countryId).map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
          <Field label="State"><Select value={f.stateId} disabled={!f.countryId} onChange={e => setF({ ...f, stateId: e.target.value, districtId: '', cityId: '' })}><option value="">Select…</option>{states.data?.filter(x => x.isActive || x.id === f.stateId).map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
          <Field label="District"><Select value={f.districtId} disabled={!f.stateId} onChange={e => setF({ ...f, districtId: e.target.value, cityId: '' })}><option value="">Select…</option>{districts.data?.filter(x => x.isActive || x.id === f.districtId).map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
          <Field label="City"><Select value={f.cityId} disabled={!f.districtId} onChange={e => setF({ ...f, cityId: e.target.value })}><option value="">Select…</option>{cities.data?.filter(x => x.isActive || x.id === f.cityId).map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
        </div>
        <p className="-mt-1 mb-3 text-xs text-slate-400">Missing a place? Add it under Locations first.</p>
        <Field label="Pincodes served (comma separated)" hint="Customers whose address pincode is not listed in any active area cannot place a home-service order."><Input value={f.postalCodes} onChange={e => setF({ ...f, postalCodes: e.target.value })} placeholder="110001, 110002" /></Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Visit fee (₹)"><Input type="number" min={0} value={f.visitFee} onChange={e => setF({ ...f, visitFee: Number(e.target.value) })} /></Field>
          <Field label="Delivery fee (₹)"><Input type="number" min={0} value={f.deliveryFee} onChange={e => setF({ ...f, deliveryFee: Number(e.target.value) })} /></Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Minimum deposit (%)" hint="Share of the order total paid to confirm an order here. 0 = nothing to pay first. Leave blank to use the shop-wide setting."><Input type="number" min={0} max={100} value={f.minDepositPercent} placeholder="Shop default" onChange={e => setF({ ...f, minDepositPercent: e.target.value === '' ? '' : Number(e.target.value) })} /></Field>
          <Field label="Discount (%)" hint="Taken off the items price of orders in this area. Visit and delivery fees are not discounted."><Input type="number" min={0} max={100} value={f.discountPercent} onChange={e => setF({ ...f, discountPercent: Number(e.target.value) })} /></Field>
        </div>
      </Modal>
    </>
  )
}

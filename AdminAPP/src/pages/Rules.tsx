import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, FlaskConical, Pencil } from 'lucide-react'
import { get, post, put } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { date } from '../lib/format'
import type { GarmentT } from '../lib/types'
import { Badge, Button, Card, DataTable, Field, Input, Loading, Modal, PageHeader, Select } from '../components/ui'

interface Rule { id: string; name: string; garmentId: string; fabricWidthInches: number | null; fabricTypeId: string | null; baseMeters: number; bandMeasurementCode: string | null; bandMin: number | null; bandMax: number | null; bandAdjustmentMeters: number; cuttingAllowanceMeters: number; wastagePercent: number; roundingIncrement: number; priority: number; version: number; effectiveFromUtc: string; effectiveToUtc: string | null; isActive: boolean }
interface Est { isProvisional: boolean; unroundedMeters: number; roundedMetersPerGarment: number; totalMeters: number; ruleName: string; ruleVersion: number; steps: { label: string; meters: number }[]; explanation: string }

export default function Rules() {
  const { has } = useAuth()
  const { data: rules, isLoading } = useQuery({ queryKey: ['rules'], queryFn: () => get<Rule[]>('/admin/rules') })
  const { data: garments } = useQuery({ queryKey: ['garments'], queryFn: () => get<GarmentT[]>('/admin/catalog/garments') })
  const [edit, setEdit] = useState<Rule | 'new' | null>(null)
  const [test, setTest] = useState(false)
  const gName = (id: string) => garments?.find(g => g.id === id)?.name ?? '—'
  return (
    <>
      <PageHeader title="Consumption rules" subtitle="Deterministic, versioned fabric calculation. Editing a rule creates a new version; calculations stay reproducible."
        actions={<><Button onClick={() => setTest(true)}><FlaskConical className="h-4 w-4" />Rule tester</Button>{has('rules.manage') && <Button variant="primary" onClick={() => setEdit('new')}><Plus className="h-4 w-4" />New rule</Button>}</>} />
      <Card pad={false}>
        {isLoading || !rules ? <Loading /> : <DataTable rows={rules} rowKey={r => r.id} columns={[
          { header: 'Rule', cell: r => <div><p className="font-medium">{r.name}</p><p className="text-xs text-slate-400">{gName(r.garmentId)} · v{r.version}</p></div> },
          { header: 'Matches', cell: r => <div className="flex flex-wrap gap-1">{r.fabricWidthInches && <Badge tone="blue">{r.fabricWidthInches}″</Badge>}{r.bandMeasurementCode && <Badge tone="violet">{r.bandMeasurementCode} {r.bandMin ?? '…'}–{r.bandMax ?? '…'}</Badge>}{!r.fabricWidthInches && !r.bandMeasurementCode && <Badge>Generic</Badge>}</div> },
          { header: 'Base', cell: r => `${r.baseMeters} m` },
          { header: 'Wastage', cell: r => `${r.wastagePercent}%` },
          { header: 'Rounding', cell: r => `${r.roundingIncrement} m` },
          { header: 'Priority', cell: r => r.priority },
          { header: 'Effective', cell: r => <span className="text-slate-500">{date(r.effectiveFromUtc)}{r.effectiveToUtc ? ` → ${date(r.effectiveToUtc)}` : ''}</span> },
          { header: 'Status', cell: r => <Badge tone={r.isActive ? 'green' : 'slate'}>{r.isActive ? 'Active' : 'Superseded'}</Badge> },
          { header: '', cell: r => has('rules.manage') && r.isActive && <Button size="sm" variant="ghost" onClick={() => setEdit(r)}><Pencil className="h-3.5 w-3.5" />New version</Button> },
        ]} />}
      </Card>
      {edit && garments && <RuleForm rule={edit === 'new' ? null : edit} garments={garments} onClose={() => setEdit(null)} />}
      {test && garments && <Tester garments={garments} onClose={() => setTest(false)} />}
    </>
  )
}

function RuleForm({ rule, garments, onClose }: { rule: Rule | null; garments: GarmentT[]; onClose: () => void }) {
  const [f, setF] = useState({ name: rule?.name ?? '', garmentId: rule?.garmentId ?? '', fabricWidthInches: rule?.fabricWidthInches ?? '' as number | '', baseMeters: rule?.baseMeters ?? 1.5, bandMeasurementCode: rule?.bandMeasurementCode ?? '', bandMin: rule?.bandMin ?? '' as number | '', bandMax: rule?.bandMax ?? '' as number | '', bandAdjustmentMeters: rule?.bandAdjustmentMeters ?? 0, cuttingAllowanceMeters: rule?.cuttingAllowanceMeters ?? 0.1, wastagePercent: rule?.wastagePercent ?? 5, roundingIncrement: rule?.roundingIncrement ?? 0.25, priority: rule?.priority ?? 100 })
  const set = (k: string, v: unknown) => setF(s => ({ ...s, [k]: v }))
  const n = (v: number | '') => v === '' ? null : v
  const body = () => ({ ...f, fabricWidthInches: n(f.fabricWidthInches), fabricTypeId: rule?.fabricTypeId ?? null, bandMeasurementCode: f.bandMeasurementCode || null, bandMin: n(f.bandMin), bandMax: n(f.bandMax), effectiveFromUtc: null, effectiveToUtc: null, isActive: true })
  const save = useAction(() => rule ? put(`/admin/rules/${rule.id}`, body()) : post('/admin/rules', body()), { success: 'Rule saved', invalidate: [['rules']], onDone: onClose })
  return (
    <Modal open wide title={rule ? `New version of "${rule.name}"` : 'New rule'} onClose={onClose} footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" loading={save.isPending} disabled={!f.name || !f.garmentId} onClick={() => save.mutate()}>Save</Button></>}>
      <div className="grid gap-3 sm:grid-cols-3">
        <div className="sm:col-span-2"><Field label="Name"><Input value={f.name} onChange={e => set('name', e.target.value)} /></Field></div>
        <Field label="Garment"><Select value={f.garmentId} disabled={!!rule} onChange={e => set('garmentId', e.target.value)}><option value="">Select…</option>{garments.map(g => <option key={g.id} value={g.id}>{g.name}</option>)}</Select></Field>
        <Field label="Base metres"><Input type="number" step="0.05" value={f.baseMeters} onChange={e => set('baseMeters', Number(e.target.value))} /></Field>
        <Field label="Fabric width (blank = any)"><Input type="number" value={f.fabricWidthInches} onChange={e => set('fabricWidthInches', e.target.value === '' ? '' : Number(e.target.value))} /></Field>
        <Field label="Priority (lower wins)"><Input type="number" value={f.priority} onChange={e => set('priority', Number(e.target.value))} /></Field>
        <Field label="Band measurement code"><Input placeholder="e.g. chest" value={f.bandMeasurementCode} onChange={e => set('bandMeasurementCode', e.target.value)} /></Field>
        <Field label="Band min (in)"><Input type="number" value={f.bandMin} onChange={e => set('bandMin', e.target.value === '' ? '' : Number(e.target.value))} /></Field>
        <Field label="Band max (in)"><Input type="number" value={f.bandMax} onChange={e => set('bandMax', e.target.value === '' ? '' : Number(e.target.value))} /></Field>
        <Field label="Band adjustment (m)"><Input type="number" step="0.05" value={f.bandAdjustmentMeters} onChange={e => set('bandAdjustmentMeters', Number(e.target.value))} /></Field>
        <Field label="Cutting allowance (m)"><Input type="number" step="0.05" value={f.cuttingAllowanceMeters} onChange={e => set('cuttingAllowanceMeters', Number(e.target.value))} /></Field>
        <Field label="Wastage %"><Input type="number" value={f.wastagePercent} onChange={e => set('wastagePercent', Number(e.target.value))} /></Field>
        <Field label="Round up to (m)"><Input type="number" step="0.05" value={f.roundingIncrement} onChange={e => set('roundingIncrement', Number(e.target.value))} /></Field>
      </div>
      <p className="text-xs text-slate-500">Formula: (Base + measurement adj + design adj + cutting allowance) × (1 + wastage %) → shrinkage → rounded up to the increment.</p>
    </Modal>
  )
}

function Tester({ garments, onClose }: { garments: GarmentT[]; onClose: () => void }) {
  const { data: fabrics } = useQuery({ queryKey: ['stock'], queryFn: () => get<{ id: string; name: string; widthInches: number }[]>('/admin/fabric/stock') })
  const [g, setG] = useState('')
  const [fab, setFab] = useState('')
  const [qty, setQty] = useState('1')
  const run = useAction(() => post<Est>('/admin/rules/test', { garmentId: g, fabricVariantId: fab || null, quantity: Number(qty), measurementVersionId: null, designOptionIds: [] }))
  const r = run.data
  return (
    <Modal open wide title="Rule tester" onClose={onClose} footer={<><Button onClick={onClose}>Close</Button><Button variant="primary" disabled={!g} loading={run.isPending} onClick={() => run.mutate()}>Calculate</Button></>}>
      <p className="text-sm text-slate-500">Dry-run the rule engine. Without a measurement version the result is provisional (no measurement bands apply).</p>
      <div className="grid gap-3 sm:grid-cols-3">
        <Field label="Garment"><Select value={g} onChange={e => setG(e.target.value)}><option value="">Select…</option>{garments.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
        <Field label="Fabric"><Select value={fab} onChange={e => setFab(e.target.value)}><option value="">Any / customer fabric</option>{fabrics?.map(x => <option key={x.id} value={x.id}>{x.name} ({x.widthInches}″)</option>)}</Select></Field>
        <Field label="Quantity"><Input type="number" min={1} value={qty} onChange={e => setQty(e.target.value)} /></Field>
      </div>
      {r && (
        <div className="rounded-xl border border-slate-200 bg-slate-50 p-4 text-sm">
          <div className="mb-3 flex items-center justify-between"><b>{r.ruleName} v{r.ruleVersion}</b>{r.isProvisional && <Badge tone="amber">Provisional</Badge>}</div>
          <ul className="space-y-1">{r.steps.map((s, i) => <li key={i} className="flex justify-between"><span className="text-slate-600">{s.label}</span><span>{s.meters.toFixed(3)} m</span></li>)}</ul>
          <div className="mt-3 flex justify-between border-t border-slate-200 pt-3"><span>Per garment (rounded)</span><b>{r.roundedMetersPerGarment} m</b></div>
          <div className="flex justify-between text-base font-semibold text-brand-800"><span>Total for {qty}</span><span>{r.totalMeters} m</span></div>
        </div>
      )}
    </Modal>
  )
}

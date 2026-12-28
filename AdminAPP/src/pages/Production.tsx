import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ArrowRightCircle, ClipboardCheck, Ruler, Scissors } from 'lucide-react'
import { get, post } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAction } from '../lib/hooks'
import { dateTime } from '../lib/format'
import type { MeasurementVersionT } from '../lib/types'
import { Button, Card, DataTable, Empty, Field, Input, Loading, Modal, PageHeader, StatusBadge, Textarea } from '../components/ui'
import { VersionTable } from '../components/MeasurementView'
import { PhotoUploader } from '../components/Photo'

interface Task { id: string; orderItemId: string; orderId: string; orderNumber: string; garmentName: string; stage: string; tailorName: string; dueDateUtc: string | null; instructions: string | null; measurementVersionId: string | null; estimatedFabricMeters: number; cuttingStarted: boolean; actualFabricMeters: number | null }
const nextLabel: Record<string, string> = { Cutting: 'Start cutting', Stitching: 'To finishing', Finishing: 'Send to QC' }

export default function Production() {
  const { has } = useAuth()
  const { data, isLoading } = useQuery({ queryKey: ['tasks'], queryFn: () => get<Task[]>('/production/tasks') })
  const { data: qcQueue } = useQuery({ enabled: has('quality.inspect'), queryKey: ['qc-queue'], queryFn: () => get<Task[]>('/production/qc-queue') })
  const [view, setView] = useState<Task | null>(null)
  const [qc, setQc] = useState<Task | null>(null)
  const [pass, setPass] = useState(true)
  const [notes, setNotes] = useState('')
  const [photoIds, setPhotoIds] = useState<string[]>([])
  const [cut, setCut] = useState<Task | null>(null)
  const [actual, setActual] = useState('')
  const { data: ver } = useQuery({ enabled: !!view?.measurementVersionId, queryKey: ['pmv', view?.measurementVersionId], queryFn: () => get<MeasurementVersionT>(`/production/measurements/${view!.measurementVersionId}`) })
  const advance = useAction((a: { id: string; actual?: number }) => post(`/production/tasks/${a.id}/complete`, a.actual != null ? { actualFabricMeters: a.actual } : undefined), { success: 'Task advanced', invalidate: [['tasks'], ['qc-queue'], ['orders'], ['order'], ['report']], onDone: () => { setCut(null); setActual('') } })
  const quality = useAction(() => post(`/production/tasks/${qc!.id}/quality`, { passed: pass, defectNotes: pass ? null : notes, photoIds: pass ? [] : photoIds }), { success: 'Quality result saved', invalidate: [['tasks'], ['qc-queue'], ['orders'], ['order']], onDone: () => { setQc(null); setNotes(''); setPass(true); setPhotoIds([]) } })

  return (
    <>
      <PageHeader title="Production floor" subtitle="Cutting, stitching, finishing and quality inspection. Production uses only verified / approved measurements." />
      <Card pad={false}>
        {isLoading || !data ? <Loading /> : (
          <DataTable rows={data} rowKey={t => t.id} empty={<Empty title="No active production tasks" />} columns={[
            { header: 'Order', cell: t => <span className="font-semibold text-brand-700">{t.orderNumber}</span> },
            { header: 'Garment', cell: t => t.garmentName },
            { header: 'Stage', cell: t => <StatusBadge status={t.stage} /> },
            { header: 'Fabric (est.)', cell: t => t.estimatedFabricMeters ? `${t.estimatedFabricMeters} m${t.actualFabricMeters != null ? ` · used ${t.actualFabricMeters} m` : ''}` : '—', className: 'text-slate-500' },
            { header: 'Tailor', cell: t => t.tailorName },
            { header: 'Due', cell: t => dateTime(t.dueDateUtc) },
            { header: 'Notes', cell: t => <span className="text-slate-500">{t.instructions ?? '—'}</span> },
            { header: '', cell: t => (
              <div className="flex justify-end gap-2">
                <Button size="sm" variant="ghost" onClick={() => setView(t)}><Ruler className="h-3.5 w-3.5" />Measurements</Button>
                {has('production.advance') && t.stage !== 'Completed' && <Button size="sm" variant="primary" loading={advance.isPending && advance.variables?.id === t.id} onClick={() => t.stage === 'Cutting' && t.cuttingStarted ? (setCut(t), setActual(String(t.estimatedFabricMeters || ''))) : advance.mutate({ id: t.id })}>{t.stage === 'Cutting' && t.cuttingStarted ? <Scissors className="h-3.5 w-3.5" /> : <ArrowRightCircle className="h-3.5 w-3.5" />}{t.stage === 'Cutting' && t.cuttingStarted ? 'Finish cutting' : (nextLabel[t.stage] ?? 'Advance')}</Button>}
              </div>) },
          ]} />
        )}
      </Card>

      {has('quality.inspect') && (
        <Card className="mt-6" title={<span className="flex items-center gap-2"><ClipboardCheck className="h-4 w-4 text-brand-600" />Awaiting quality check</span>} pad={false}>
          <DataTable rows={qcQueue ?? []} rowKey={t => t.id} empty={<Empty title="Nothing awaiting inspection" />} columns={[
            { header: 'Order', cell: t => <span className="font-semibold text-brand-700">{t.orderNumber}</span> },
            { header: 'Garment', cell: t => t.garmentName }, { header: 'Tailor', cell: t => t.tailorName },
            { header: '', cell: t => <div className="flex justify-end gap-2"><Button size="sm" variant="ghost" onClick={() => setView(t)}><Ruler className="h-3.5 w-3.5" />Measurements</Button><Button size="sm" variant="primary" onClick={() => setQc(t)}>Inspect</Button></div> },
          ]} />
        </Card>
      )}

      <Modal open={!!cut} title={`Cutting finished — ${cut?.garmentName}`} onClose={() => setCut(null)}
        footer={<><Button onClick={() => advance.mutate({ id: cut!.id })} loading={advance.isPending}>Skip</Button><Button variant="primary" disabled={!(Number(actual) > 0)} loading={advance.isPending} onClick={() => advance.mutate({ id: cut!.id, actual: Number(actual) })}>Save & continue</Button></>}>
        <p className="text-sm text-slate-600">Record the fabric actually used. It is compared with the estimate (<b>{cut?.estimatedFabricMeters} m</b>) in the fabric report, which is how the consumption rules get tuned.</p>
        <Field label="Fabric used (metres)"><Input type="number" min={0} step="0.05" autoFocus value={actual} onChange={e => setActual(e.target.value)} /></Field>
      </Modal>
      <Modal open={!!view} wide title={`Measurements — ${view?.garmentName}`} onClose={() => setView(null)}>{ver ? <VersionTable v={ver} /> : <Loading />}</Modal>
      <Modal open={!!qc} title={`Quality check — ${qc?.garmentName}`} onClose={() => setQc(null)}
        footer={<><Button onClick={() => setQc(null)}>Cancel</Button><Button variant={pass ? 'primary' : 'danger'} loading={quality.isPending} disabled={!pass && notes.trim().length < 3} onClick={() => quality.mutate()}>{pass ? 'Pass' : 'Fail & send to rework'}</Button></>}>
        <div className="grid grid-cols-2 gap-2">
          <Button variant={pass ? 'primary' : 'secondary'} onClick={() => setPass(true)}>Pass</Button>
          <Button variant={!pass ? 'danger' : 'secondary'} onClick={() => setPass(false)}>Fail</Button>
        </div>
        {!pass && <><Field label="Defect notes"><Textarea value={notes} onChange={e => setNotes(e.target.value)} /></Field><Field label="Defect photos (optional)"><PhotoUploader key={qc?.id} kind="QualityDefect" orderId={qc!.orderId} onChange={setPhotoIds} /></Field></>}
      </Modal>
    </>
  )
}


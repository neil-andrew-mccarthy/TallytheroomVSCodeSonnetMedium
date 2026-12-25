import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { api } from '../api'
import { Field } from '../components/Field'
import { Bar, ErrorText, ExportLinks, Kpi, Loading, PageHeader, Select, Table, TextArea, Warmth } from '../components/ui'
import { dateTime, fullName, money, statusLabel, toPence } from '../format'
import { useAction, useGet } from '../hooks'
import type { EventRow, Question, Roi, TeamMember, Warm } from '../types'

interface EventData {
  id: string; title: string; status: string; venue: string; capacity: number; pricePence: number; startAt: string; endAt: string
  publicPath: string; seatsTaken: number; noShowRecovery: boolean; counts: Record<string, number>
}
interface Attendee {
  id: string; contactId: string; firstName: string; lastName: string; email: string; company: string; status: string
  paid: boolean; warmthStatus: Warm; answers: Record<string, string>; offerExpiresAt: string | null; createdAt: string
}
interface Handoff {
  contacts: { contactId: string; firstName: string; lastName: string; email: string; company: string; warmthStatus: Warm }[]
  unmarked: number; thankYouSent: boolean
}

const tabs = ['Overview', 'Attendees', 'Waitlist', 'Emails', 'ROI', 'Settings'] as const

export default function EventDetail() {
  const { id = '' } = useParams()
  const query = useGet<EventData>(`/events/${id}`)
  const [tab, setTab] = useState<(typeof tabs)[number]>('Overview')
  const [handoff, setHandoff] = useState<Handoff>()
  const close = useAction(() => api<Handoff>(`/events/${id}/close`, 'POST'), setHandoff)
  const template = useAction(() => api('/templates', 'POST', { eventId: id }))
  const publish = useAction(() => api(`/events/${id}/publish`, 'POST'))

  const e = query.data
  if (!e) return <Loading query={query} />
  const started = e.startAt <= new Date().toISOString()

  return (
    <>
      <PageHeader title={e.title}>
        <span className="rounded-full bg-subtle px-2 py-1 text-xs font-semibold capitalize">{e.status}</span>
        <Link className="btn" to={`/events/${id}/edit`}>Edit</Link>
        <button type="button" className="btn" onClick={() => template.mutate(undefined)}>Save as Template</button>
        {e.status === 'draft' && <button type="button" className="btn-primary" onClick={() => publish.mutate(undefined)}>Publish</button>}
        {e.status !== 'draft' && started && (
          <button type="button" className="btn-primary" onClick={() => close.mutate(undefined)}>
            {e.status === 'closed' ? 'Review follow-ups' : 'Close Event'}
          </button>
        )}
      </PageHeader>
      <ErrorText error={close.error ?? template.error ?? publish.error} />
      {template.isSuccess && <p role="status" className="mb-3 text-sm">Saved to Templates.</p>}
      {handoff && <HandoffPanel eventId={id} handoff={handoff} onDone={() => setHandoff(undefined)} />}

      <div role="tablist" aria-label="Event sections" className="mb-5 flex gap-1 overflow-x-auto border-b border-border">
        {tabs.map((name) => (
          <button key={name} role="tab" type="button" aria-selected={tab === name} onClick={() => setTab(name)}
            className={`cursor-pointer border-b-2 px-3 py-2 text-sm font-medium ${tab === name ? 'border-link' : 'border-transparent text-secondary'}`}>
            {name}
          </button>
        ))}
      </div>

      {tab === 'Overview' && (
        <div className="space-y-4">
          <p>{dateTime(e.startAt)} · {e.venue || 'No venue set'} · {e.pricePence ? money(e.pricePence) : 'Free'}</p>
          <div className="max-w-md">
            <p className="mb-1 text-sm">{e.seatsTaken} of {e.capacity} places taken</p>
            <Bar value={e.seatsTaken} max={e.capacity} label="Places taken" />
          </div>
          <div className="grid max-w-2xl grid-cols-2 gap-3 sm:grid-cols-4">
            {['Registered', 'Waitlisted', 'Attended', 'NoShow'].map((k) => (
              <Kpi key={k} label={k === 'NoShow' ? 'No-shows' : k} value={e.counts[k] ?? 0} />
            ))}
          </div>
          {e.status !== 'draft' && (
            <p className="text-sm">Public page: <a className="link" href={e.publicPath} target="_blank" rel="noreferrer">{location.origin + e.publicPath}</a></p>
          )}
        </div>
      )}
      {tab === 'Attendees' && <Attendees eventId={id} />}
      {tab === 'Waitlist' && <Attendees eventId={id} waitlist />}
      {tab === 'Emails' && <Emails eventId={id} />}
      {tab === 'ROI' && <RoiTab eventId={id} />}
      {tab === 'Settings' && <Settings event={e} />}
    </>
  )
}

function Attendees({ eventId, waitlist = false }: { eventId: string; waitlist?: boolean }) {
  const query = useGet<{ rows: Attendee[]; questions: Question[] }>(`/events/${eventId}/registrations`)
  const events = useGet<EventRow[]>('/events')
  const [editing, setEditing] = useState<Attendee>()
  const update = useAction(({ id, ...body }: { id: string; status?: string; paid?: boolean; eventId?: string; answers?: Record<string, string> }) =>
    api(`/registrations/${id}`, 'PATCH', body))
  const remove = useAction((id: string) => api(`/registrations/${id}`, 'DELETE'))
  const add = useAction(
    (form: HTMLFormElement) =>
      api<{ status: string }>(`/events/${eventId}/registrations`, 'POST', Object.fromEntries(new FormData(form))),
    (_, form) => form.reset(),
  )
  const edit = useAction(
    (body: Record<string, string>) => api(`/contacts/${editing!.contactId}`, 'PATCH', body),
    () => setEditing(undefined),
  )
  if (!query.data) return <Loading query={query} />
  const { questions } = query.data
  const rows = query.data.rows.filter((r) => (waitlist ? r.status === 'waitlisted' : r.status !== 'waitlisted'))
  const others = (events.data ?? []).filter((e) => e.id !== eventId && e.status === 'published' && e.endAt > new Date().toISOString())

  return (
    <div className="space-y-4">
      {!waitlist && (
        <>
          <div className="flex flex-wrap justify-end gap-2"><ExportLinks resource="attendees" params={{ eventId }} /></div>
          <form className="card flex flex-wrap items-end gap-3" onSubmit={(e) => { e.preventDefault(); add.mutate(e.currentTarget) }}>
            <Field label="Email" name="email" type="email" required />
            <Field label="First name" name="firstName" />
            <Field label="Last name" name="lastName" />
            <Field label="Company" name="company" />
            <button className="btn" disabled={add.isPending}>Add manually</button>
            <ErrorText error={add.error} />
            {add.data?.status === 'waitlisted' && <p role="status" className="text-sm">The event is full, so they joined the waitlist.</p>}
          </form>
        </>
      )}
      <ErrorText error={update.error ?? remove.error} />
      {editing && (
        <form className="card flex flex-wrap items-end gap-3"
          onSubmit={(e) => { e.preventDefault(); edit.mutate(Object.fromEntries(new FormData(e.currentTarget)) as Record<string, string>) }}>
          <Field key={`f${editing.id}`} label="First name" name="firstName" defaultValue={editing.firstName} />
          <Field key={`l${editing.id}`} label="Last name" name="lastName" defaultValue={editing.lastName} />
          <Field key={`e${editing.id}`} label="Email" name="email" defaultValue={editing.email} />
          <Field key={`c${editing.id}`} label="Company" name="company" defaultValue={editing.company} />
          <button className="btn">Save</button>
          <button type="button" className="btn" onClick={() => setEditing(undefined)}>Close</button>
          <ErrorText error={edit.error} />
        </form>
      )}
      <Table head={['Name', 'Company', 'Warmth', 'Status', 'Paid', ...questions.map((q) => q.label), waitlist ? 'Offer expires' : 'Check-in', 'Manage']}
        empty={waitlist ? 'Nobody is waiting.' : 'No attendees yet.'}>
        {rows.map((r) => (
          <tr key={r.id}>
            <td><Link className="link" to={`/contacts/${r.contactId}`}>{fullName(r)}</Link><div className="text-secondary">{r.email}</div></td>
            <td>{r.company}</td>
            <td><Warmth status={r.warmthStatus} /></td>
            <td>{statusLabel[r.status]}</td>
            <td><input type="checkbox" aria-label={`Paid: ${r.email}`} key={String(r.paid)} defaultChecked={r.paid} onChange={(e) => update.mutate({ id: r.id, paid: e.target.checked })} /></td>
            {questions.map((q) => <td key={q.id}>{r.answers[q.id]}</td>)}
            <td className="whitespace-nowrap">
              {waitlist ? (r.offerExpiresAt ? dateTime(r.offerExpiresAt) : 'Not offered yet') : r.status !== 'cancelled' && (
                <>
                  <button type="button" className="btn mr-1" aria-pressed={r.status === 'attended'} onClick={() => update.mutate({ id: r.id, status: 'attended' })}>Attended</button>
                  <button type="button" className="btn" aria-pressed={r.status === 'noShow'} onClick={() => update.mutate({ id: r.id, status: 'noShow' })}>No-show</button>
                </>
              )}
            </td>
            <td>
              <select className="input w-40" aria-label={`Manage ${r.email}`} value=""
                onChange={(e) => {
                  const [action, value] = e.target.value.split(':')
                  if (action === 'edit') setEditing(r)
                  if (action === 'status') update.mutate({ id: r.id, status: value })
                  if (action === 'move') update.mutate({ id: r.id, eventId: value })
                  if (action === 'remove' && confirm(`Remove ${r.email} from this event?`)) remove.mutate(r.id)
                }}>
                <option value="">Choose…</option>
                <option value="edit">Edit details</option>
                {r.status !== 'registered' && <option value="status:registered">Set as registered</option>}
                {r.status !== 'waitlisted' && <option value="status:waitlisted">Move to waitlist</option>}
                {r.status !== 'cancelled' && <option value="status:cancelled">Cancel booking</option>}
                {others.map((o) => <option key={o.id} value={`move:${o.id}`}>Move to {o.title} ({dateTime(o.startAt)})</option>)}
                <option value="remove">Remove</option>
              </select>
            </td>
          </tr>
        ))}
      </Table>
    </div>
  )
}

function HandoffPanel({ eventId, handoff, onDone }: { eventId: string; handoff: Handoff; onDone: () => void }) {
  const team = useGet<TeamMember[]>('/team')
  const [picks, setPicks] = useState(() =>
    Object.fromEntries(handoff.contacts.map((c) => [c.contactId, { include: true, assigneeId: '', value: '' }])))
  const create = useAction(
    () => api('/deals/bulk', 'POST', {
      sourceEventId: eventId,
      deals: handoff.contacts.filter((c) => picks[c.contactId].include).map((c) => ({
        contactId: c.contactId, assigneeId: picks[c.contactId].assigneeId || null, valuePence: toPence(picks[c.contactId].value),
      })),
    }),
    onDone,
  )
  const set = (id: string, change: object) => setPicks((p) => ({ ...p, [id]: { ...p[id], ...change } }))
  return (
    <section className="card mb-6">
      <h2 className="text-lg font-semibold">Follow-ups</h2>
      <p className="mt-1 text-sm text-secondary">
        Hot and Warm attendees without a deal. {handoff.thankYouSent ? 'Thank-you emails have already gone.' : 'Creating deals also sends every attendee a thank-you with a feedback link.'}
        {handoff.unmarked > 0 && ` ${handoff.unmarked} booking(s) are not marked Attended or No-show yet.`}
      </p>
      <Table head={['Include', 'Name', 'Warmth', 'Assign to', 'Value (£)']} empty="No Hot or Warm attendees to hand over.">
        {handoff.contacts.map((c) => (
          <tr key={c.contactId}>
            <td><input type="checkbox" aria-label={`Include ${c.email}`} checked={picks[c.contactId].include} onChange={(e) => set(c.contactId, { include: e.target.checked })} /></td>
            <td>{fullName(c)}<div className="text-secondary">{c.company}</div></td>
            <td><Warmth status={c.warmthStatus} /></td>
            <td>
              <select className="input" aria-label={`Assign ${c.email}`} value={picks[c.contactId].assigneeId} onChange={(e) => set(c.contactId, { assigneeId: e.target.value })}>
                <option value="">Unassigned</option>
                {team.data?.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
              </select>
            </td>
            <td><input className="input w-28" type="number" min={0} aria-label={`Value for ${c.email}`} value={picks[c.contactId].value} onChange={(e) => set(c.contactId, { value: e.target.value })} /></td>
          </tr>
        ))}
      </Table>
      <ErrorText error={create.error} />
      <div className="mt-3 flex gap-2">
        <button type="button" className="btn-primary" disabled={create.isPending} onClick={() => create.mutate(undefined)}>Create Deals</button>
        <button type="button" className="btn" onClick={onDone}>Later</button>
      </div>
    </section>
  )
}

function Emails({ eventId }: { eventId: string }) {
  const query = useGet<{ type: string; subject: string; body: string }[]>(`/email-templates?eventId=${eventId}`)
  const save = useAction((body: { emails: unknown[] }) => api(`/events/${eventId}`, 'PATCH', body))
  if (!query.data) return <Loading query={query} />
  function submit(e: FormEvent<HTMLFormElement>, type: string) {
    e.preventDefault()
    save.mutate({ emails: [{ type, ...Object.fromEntries(new FormData(e.currentTarget)) }] })
  }
  return (
    <div className="max-w-2xl space-y-4">
      {save.isSuccess && <p role="status" className="text-sm">Saved.</p>}
      <ErrorText error={save.error} />
      {query.data.filter((t) => t.type !== 'invite').map((t) => (
        <details key={t.type} className="card">
          <summary className="cursor-pointer font-semibold">{t.type.replace(/([A-Z])/g, ' $1').replace(/^./, (c) => c.toUpperCase())}</summary>
          <form className="mt-3 space-y-3" onSubmit={(e) => submit(e, t.type)}>
            <Field label="Subject" name="subject" defaultValue={t.subject} />
            <TextArea label="Message" name="body" rows={9} defaultValue={t.body} />
            <button className="btn">Save</button>
          </form>
        </details>
      ))}
    </div>
  )
}

function RoiTab({ eventId }: { eventId: string }) {
  const query = useGet<{ roi: Roi; costs: { id: string; label: string; amountPence: number }[] }>(`/events/${eventId}/roi`)
  const [label, setLabel] = useState('')
  const [amount, setAmount] = useState('')
  const add = useAction(
    () => api(`/events/${eventId}/costs`, 'POST', { label, amountPence: toPence(amount) }),
    () => { setLabel(''); setAmount('') },
  )
  const remove = useAction((id: string) => api(`/costs/${id}`, 'DELETE'))
  if (!query.data) return <Loading query={query} />
  const { roi, costs } = query.data
  const funnel = [['Registered', roi.registered], ['Attended', roi.attended], ['Deals', roi.deals], ['Won', roi.won]] as const
  return (
    <div className="space-y-6">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-3">
        <Kpi label={`Ticket revenue (${roi.paidCount} paid)`} value={money(roi.ticketRevenuePence)} />
        <Kpi label="Total costs" value={money(roi.costsPence)} />
        <Kpi label="Net profit (tickets + won − costs)" value={money(roi.netProfitPence)} />
        <Kpi label="Open pipeline" value={money(roi.pipelinePence)} />
        <Kpi label="Won revenue" value={money(roi.wonPence)} />
        <Kpi label="ROI (net ÷ costs)" value={roi.roiPercent === null ? '—' : `${roi.roiPercent}%`} />
      </div>
      <section className="card max-w-xl space-y-3">
        <h2 className="font-semibold">Conversion</h2>
        {funnel.map(([name, value], i) => (
          <div key={name}>
            <p className="mb-1 text-sm">{name}: {value}{i > 0 && funnel[i - 1][1] > 0 && ` (${Math.round((value / funnel[i - 1][1]) * 100)}% of ${funnel[i - 1][0].toLowerCase()})`}</p>
            <Bar value={value} max={roi.registered} label={name} />
          </div>
        ))}
      </section>
      <section className="card max-w-xl">
        <h2 className="mb-2 font-semibold">Costs</h2>
        <Table head={['Item', 'Amount', '']} empty="No costs entered.">
          {costs.map((c) => (
            <tr key={c.id}>
              <td>{c.label}</td>
              <td>{money(c.amountPence)}</td>
              <td><button type="button" className="btn" onClick={() => remove.mutate(c.id)}>Remove</button></td>
            </tr>
          ))}
        </Table>
        <form className="mt-3 flex flex-wrap items-end gap-3" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
          <Field label="Item (venue, trainer, catering)" name="label" value={label} onChange={(e) => setLabel(e.target.value)} />
          <Field label="Amount (£)" name="amount" type="number" min={0} step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} />
          <button className="btn">Add cost</button>
          <ErrorText error={add.error} />
        </form>
      </section>
    </div>
  )
}

function Settings({ event }: { event: EventData }) {
  const navigate = useNavigate()
  const [start, setStart] = useState('')
  const recovery = useAction((on: boolean) => api(`/events/${event.id}`, 'PATCH', { noShowRecovery: on }))
  const duplicate = useAction(
    () => api<{ id: string }>(`/events/${event.id}/duplicate`, 'POST', { startLocal: start || null }),
    (copy) => navigate(`/events/${copy.id}/edit`),
  )
  return (
    <div className="max-w-xl space-y-4">
      <Select label="No-show recovery" value={event.noShowRecovery ? 'on' : 'off'} onChange={(e) => recovery.mutate(e.target.value === 'on')}>
        <option value="off">Off</option>
        <option value="on">On: email no-shows the next date 2 hours after the event, and again 3 days later</option>
      </Select>
      <p className="text-sm text-secondary">Change capacity, price and page content with Edit.</p>
      <div className="card space-y-3">
        <h2 className="font-semibold">Duplicate</h2>
        <Field label="New start (UK time, optional)" name="start" type="datetime-local" value={start} onChange={(e) => setStart(e.target.value)} />
        <button type="button" className="btn" onClick={() => duplicate.mutate(undefined)}>Duplicate as draft</button>
        <ErrorText error={duplicate.error ?? recovery.error} />
      </div>
    </div>
  )
}

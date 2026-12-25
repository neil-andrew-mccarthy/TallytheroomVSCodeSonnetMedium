import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { api } from '../api'
import { Field } from '../components/Field'
import { ErrorText, Loading, PageHeader, Table, TextArea, Warmth } from '../components/ui'
import { date, dateTime, fullName, money, statusLabel, toPence } from '../format'
import { useAction, useGet } from '../hooks'
import type { Warm } from '../types'

interface Contact {
  id: string; firstName: string; lastName: string; email: string; phone: string; company: string; jobTitle: string
  dietaryNeeds: string; tags: string[]; warmthScore: number; warmthStatus: Warm; interestedInHouse: boolean
  gdprConsentAt: string | null; unsubscribedAt: string | null
  registrations: { id: string; eventId: string; title: string; startAt: string; status: string; feedbackRating: number | null; feedbackComment: string | null }[]
  deals: { id: string; stage: string; valuePence: number }[]
}

const fields = [
  ['firstName', 'First name'], ['lastName', 'Last name'], ['email', 'Email'], ['phone', 'Phone'],
  ['company', 'Company'], ['jobTitle', 'Job title'], ['dietaryNeeds', 'Dietary needs'],
] as const

export default function ContactDetail() {
  const { id = '' } = useParams()
  const query = useGet<Contact>(`/contacts/${id}`)
  const timeline = useGet<{ id: string; type: string; description: string; createdAt: string; by: string | null }[]>(`/contacts/${id}/timeline`)
  const [editing, setEditing] = useState(false)
  const [note, setNote] = useState('')
  const [value, setValue] = useState('')
  const save = useAction((body: object) => api(`/contacts/${id}`, 'PATCH', body), () => setEditing(false))
  const addNote = useAction(() => api(`/contacts/${id}/notes`, 'POST', { text: note }), () => setNote(''))
  const addDeal = useAction(
    () => api('/deals/bulk', 'POST', { deals: [{ contactId: id, valuePence: toPence(value) }] }),
    () => setValue(''),
  )
  const c = query.data
  if (!c) return <Loading query={query} />

  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    const data = new FormData(e.currentTarget)
    save.mutate({
      ...Object.fromEntries(data),
      tags: String(data.get('tags')).split(',').map((t) => t.trim()).filter(Boolean),
      interestedInHouse: data.get('interestedInHouse') === 'on',
    })
  }

  return (
    <>
      <PageHeader title={fullName(c)}>
        <Warmth status={c.warmthStatus} />
        <span className="text-sm text-secondary">Score {c.warmthScore}</span>
        <button type="button" className="btn" onClick={() => setEditing(!editing)}>{editing ? 'Cancel' : 'Edit'}</button>
      </PageHeader>
      <div className="grid gap-6 xl:grid-cols-2">
        <div className="space-y-6">
          <section className="card">
            {editing ? (
              <form onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
                {fields.map(([key, label]) => <Field key={key} label={label} name={key} defaultValue={c[key]} errors={save.fields[key]} />)}
                <Field label="Tags (comma separated)" name="tags" defaultValue={c.tags.join(', ')} />
                <label className="flex gap-2 text-sm">
                  <input type="checkbox" name="interestedInHouse" defaultChecked={c.interestedInHouse} />Interested in in-house training
                </label>
                <button className="btn-primary">Save</button>
                <ErrorText error={save.error} />
              </form>
            ) : (
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
                {fields.map(([key, label]) => (
                  <div key={key} className="contents"><dt className="text-secondary">{label}</dt><dd>{c[key] || '—'}</dd></div>
                ))}
                <dt className="text-secondary">Tags</dt><dd>{c.tags.join(', ') || '—'}</dd>
                <dt className="text-secondary">In-house interest</dt><dd>{c.interestedInHouse ? 'Yes' : 'No'}</dd>
                <dt className="text-secondary">Consent</dt><dd>{c.gdprConsentAt ? dateTime(c.gdprConsentAt) : 'None recorded'}</dd>
                <dt className="text-secondary">Invitations</dt><dd>{c.unsubscribedAt ? `Unsubscribed ${date(c.unsubscribedAt)}` : 'Subscribed'}</dd>
              </dl>
            )}
          </section>
          <section className="card">
            <h2 className="mb-2 font-semibold">Events</h2>
            <Table head={['Event', 'Date', 'Status', 'Feedback']} empty="No registrations.">
              {c.registrations.map((r) => (
                <tr key={r.id}>
                  <td><Link className="link" to={`/events/${r.eventId}`}>{r.title}</Link></td>
                  <td>{date(r.startAt)}</td>
                  <td>{statusLabel[r.status]}</td>
                  <td>{r.feedbackRating ? `${r.feedbackRating}/5 ${r.feedbackComment ?? ''}` : ''}</td>
                </tr>
              ))}
            </Table>
          </section>
          <section className="card">
            <h2 className="mb-2 font-semibold">Deals</h2>
            <Table head={['Stage', 'Value']} empty="No deals.">
              {c.deals.map((d) => (
                <tr key={d.id}><td><Link className="link capitalize" to="/pipeline">{d.stage}</Link></td><td>{money(d.valuePence)}</td></tr>
              ))}
            </Table>
            <form className="mt-3 flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); addDeal.mutate(undefined) }}>
              <Field label="Value (£)" name="value" type="number" min={0} value={value} onChange={(e) => setValue(e.target.value)} />
              <button className="btn">Create Deal</button>
              <ErrorText error={addDeal.error} />
            </form>
          </section>
        </div>
        <section className="card">
          <h2 className="mb-3 font-semibold">Timeline</h2>
          <form className="mb-4 space-y-2" onSubmit={(e) => { e.preventDefault(); addNote.mutate(undefined) }}>
            <TextArea label="Note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} required />
            <button className="btn">Add Note</button>
            <ErrorText error={addNote.error} />
          </form>
          <ol className="space-y-3 text-sm">
            {timeline.data?.map((a) => (
              <li key={a.id} className="border-l-2 border-border pl-3">
                <p className="whitespace-pre-line">{a.description}</p>
                <p className="text-secondary">{dateTime(a.createdAt)}{a.by ? ` · ${a.by}` : ''}</p>
              </li>
            ))}
          </ol>
        </section>
      </div>
    </>
  )
}

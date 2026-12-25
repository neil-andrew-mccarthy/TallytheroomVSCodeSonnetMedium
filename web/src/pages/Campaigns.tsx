import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../api'
import { Field } from '../components/Field'
import { ErrorText, Loading, PageHeader, Select, Table, TextArea } from '../components/ui'
import { date } from '../format'
import { useAction, useGet } from '../hooks'
import type { EventRow } from '../types'

interface Campaign {
  id: string; name: string; status: string; smartTiming: boolean; createdAt: string; event: string | null
  queued: number; sent: number; opened: number; clicked: number
}

export default function Campaigns() {
  const query = useGet<Campaign[]>('/campaigns')
  const [creating, setCreating] = useState(false)
  const send = useAction(({ id, smart }: { id: string; smart: boolean }) => api(`/campaigns/${id}/send?smart=${smart}`, 'POST'))
  return (
    <>
      <PageHeader title="Campaigns">
        <button type="button" className="btn-primary" onClick={() => setCreating(!creating)}>{creating ? 'Close' : 'New Campaign'}</button>
      </PageHeader>
      {creating && <NewCampaign onDone={() => setCreating(false)} />}
      <ErrorText error={send.error} />
      {!query.data ? <Loading query={query} /> : (
        <Table head={['Campaign', 'Event', 'Created', 'Sent', 'Opened', 'Clicked', '']} empty="No campaigns yet.">
          {query.data.map((c) => (
            <tr key={c.id}>
              <td>{c.name}</td>
              <td>{c.event}</td>
              <td>{date(c.createdAt)}</td>
              <td>{c.sent} of {c.queued}</td>
              <td>{c.opened}</td>
              <td>{c.clicked}</td>
              <td className="whitespace-nowrap">
                {c.status === 'draft' ? (
                  <>
                    <button type="button" className="btn mr-1" disabled={send.isPending} onClick={() => send.mutate({ id: c.id, smart: true })}>Send with Smart Timing</button>
                    <button type="button" className="btn" disabled={send.isPending} onClick={() => confirm(`Send “${c.name}” now?`) && send.mutate({ id: c.id, smart: false })}>Send Now</button>
                  </>
                ) : c.smartTiming ? 'Sent with smart timing' : 'Sent'}
              </td>
            </tr>
          ))}
        </Table>
      )}
    </>
  )
}

function NewCampaign({ onDone }: { onDone: () => void }) {
  const events = useGet<EventRow[]>('/events')
  const defaults = useGet<{ type: string; subject: string; body: string }[]>('/email-templates')
  const [name, setName] = useState('')
  const [eventId, setEventId] = useState('')
  const [warmth, setWarmth] = useState<string[]>([])
  const [tag, setTag] = useState('')
  const [attendedTitle, setAttendedTitle] = useState('')
  const [attendedEventId, setAttendedEventId] = useState('')
  const [subject, setSubject] = useState<string>()
  const [message, setMessage] = useState<string>()
  const invite = defaults.data?.find((t) => t.type === 'invite')

  const segment = {
    warmth, tag: tag || null, attendedTitle: attendedTitle || null,
    attendedEventId: attendedEventId || null, notRegisteredEventId: eventId || null,
  }
  const preview = useQuery({
    queryKey: ['segment-preview', segment],
    queryFn: () => api<{ count: number }>('/campaigns/segment-preview', 'POST', segment),
  }).data?.count
  const save = useAction(
    () => api('/campaigns', 'POST', {
      name, eventId: eventId || null, segment, smartTiming: true,
      subject: subject ?? invite?.subject, body: message ?? invite?.body,
    }),
    onDone,
  )
  const upcoming = events.data?.filter((e) => e.status === 'published' && e.startAt > new Date().toISOString()) ?? []

  return (
    <form className="card mb-6 grid gap-4 lg:grid-cols-2" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
      <div className="space-y-3">
        <Field label="Campaign name" name="name" required value={name} onChange={(e) => setName(e.target.value)} />
        <Select label="Invite to" required value={eventId} onChange={(e) => setEventId(e.target.value)}>
          <option value="">Choose a published event…</option>
          {upcoming.map((e) => <option key={e.id} value={e.id}>{e.title} · {date(e.startAt)}</option>)}
        </Select>
        <fieldset className="text-sm">
          <legend className="font-medium">Warmth (none ticked means everyone)</legend>
          {['hot', 'warm', 'cold'].map((w) => (
            <label key={w} className="mr-4 capitalize">
              <input type="checkbox" className="mr-1" checked={warmth.includes(w)}
                onChange={(e) => setWarmth((list) => (e.target.checked ? [...list, w] : list.filter((x) => x !== w)))} />
              {w}
            </label>
          ))}
        </fieldset>
        <Field label="Attended any course whose title contains" name="attendedTitle" value={attendedTitle} onChange={(e) => setAttendedTitle(e.target.value)} />
        <Select label="Attended this event" value={attendedEventId} onChange={(e) => setAttendedEventId(e.target.value)}>
          <option value="">Any</option>
          {events.data?.map((e) => <option key={e.id} value={e.id}>{e.title} · {date(e.startAt)}</option>)}
        </Select>
        <Field label="Has tag" name="tag" value={tag} onChange={(e) => setTag(e.target.value)} />
        <p role="status" className="font-semibold">{preview === undefined ? 'Counting…' : `${preview} contact(s) match`}</p>
        <p className="text-sm text-secondary">People already booked on the event, or unsubscribed, are left out.</p>
      </div>
      <div className="space-y-3">
        <Field label="Subject" name="subject" value={subject ?? invite?.subject ?? ''} onChange={(e) => setSubject(e.target.value)} />
        <TextArea label="Message" rows={10} value={message ?? invite?.body ?? ''} onChange={(e) => setMessage(e.target.value)} />
        <button className="btn-primary" disabled={save.isPending}>Save campaign</button>
        <ErrorText error={save.error} />
      </div>
    </form>
  )
}

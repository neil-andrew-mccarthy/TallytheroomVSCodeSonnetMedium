import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { api } from '../api'
import { Field } from '../components/Field'
import { ErrorText, Loading, PageHeader } from '../components/ui'
import { money } from '../format'
import { useAction, useGet } from '../hooks'

interface Template { id: string; name: string; title: string; venue: string; capacity: number; pricePence: number }

export default function Templates() {
  const query = useGet<Template[]>('/templates')
  return (
    <>
      <PageHeader title="Templates" />
      {!query.data ? <Loading query={query} /> : query.data.length === 0 ? (
        <p className="text-secondary">Open an <Link className="link" to="/events">event</Link> and choose “Save as Template”.</p>
      ) : (
        <div className="grid gap-4 lg:grid-cols-2">
          {query.data.map((t) => <Card key={t.id} template={t} />)}
        </div>
      )}
    </>
  )
}

function Card({ template: t }: { template: Template }) {
  const navigate = useNavigate()
  const [start, setStart] = useState('')
  const [venue, setVenue] = useState(t.venue)
  const use = useAction(
    () => api<{ id: string }>(`/templates/${t.id}/create-event`, 'POST', { startLocal: start || null, venue }),
    (event) => navigate(`/events/${event.id}`),
  )
  const rename = useAction((name: string) => api(`/templates/${t.id}`, 'PATCH', { eventId: t.id, name }))
  const remove = useAction(() => api(`/templates/${t.id}`, 'DELETE'))
  return (
    <section className="card space-y-3">
      <h2 className="font-semibold">{t.name}</h2>
      <p className="text-sm text-secondary">{t.title} · {t.capacity} places · {t.pricePence ? money(t.pricePence) : 'Free'}</p>
      <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); use.mutate(undefined) }}>
        <Field label="Date and time (UK)" name={`start-${t.id}`} type="datetime-local" required value={start} onChange={(e) => setStart(e.target.value)} />
        <Field label="Venue" name={`venue-${t.id}`} value={venue} onChange={(e) => setVenue(e.target.value)} />
        <div className="flex flex-wrap gap-2">
          <button className="btn-primary" disabled={use.isPending}>Use and publish</button>
          <button type="button" className="btn"
            onClick={() => { const name = prompt('Template name', t.name); if (name) rename.mutate(name) }}>Edit name</button>
          <button type="button" className="btn" onClick={() => confirm(`Delete ${t.name}?`) && remove.mutate(undefined)}>Delete</button>
        </div>
      </form>
      <p className="text-sm text-secondary">To change its contents, edit an event made from it and save a new template.</p>
      <ErrorText error={use.error ?? rename.error ?? remove.error} />
    </section>
  )
}

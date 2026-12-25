import { Link, useNavigate } from 'react-router'
import { api } from '../api'
import { Bar, ErrorText, Loading, PageHeader, Table } from '../components/ui'
import { date, money } from '../format'
import { useAction, useGet } from '../hooks'
import type { EventRow } from '../types'

export default function Events() {
  const query = useGet<EventRow[]>('/events')
  const navigate = useNavigate()
  const duplicate = useAction(
    (id: string) => api<{ id: string }>(`/events/${id}/duplicate`, 'POST', {}),
    (copy) => navigate(`/events/${copy.id}/edit`),
  )
  const now = new Date().toISOString()
  const events = query.data ?? []
  const groups = [
    { title: 'Upcoming', rows: events.filter((e) => e.status === 'published' && e.endAt > now).reverse() },
    { title: 'Drafts', rows: events.filter((e) => e.status === 'draft') },
    { title: 'Past', rows: events.filter((e) => e.status === 'closed' || (e.status === 'published' && e.endAt <= now)) },
  ]
  return (
    <>
      <PageHeader title="Events">
        <Link className="btn" to="/templates">New from Template</Link>
        <Link className="btn-primary" to="/events/new">New Event</Link>
      </PageHeader>
      <ErrorText error={duplicate.error} />
      {!query.data ? <Loading query={query} /> : groups.map((group) => (
        <section key={group.title} className="mb-8">
          <h2 className="mb-2 text-lg font-semibold">{group.title}</h2>
          <Table head={['Event', 'Date', 'Venue', 'Fill', 'Revenue', '']}>
            {group.rows.map((e) => (
              <tr key={e.id}>
                <td><Link className="link" to={`/events/${e.id}`}>{e.title}</Link></td>
                <td>{date(e.startAt)}</td>
                <td>{e.venue}</td>
                <td className="min-w-32">
                  {e.registered}/{e.capacity}
                  <Bar value={e.registered} max={e.capacity} label={`${e.title} fill rate`} />
                </td>
                <td>{money(e.revenuePence)}</td>
                <td><button type="button" className="btn" onClick={() => duplicate.mutate(e.id)}>Duplicate</button></td>
              </tr>
            ))}
          </Table>
        </section>
      ))}
    </>
  )
}

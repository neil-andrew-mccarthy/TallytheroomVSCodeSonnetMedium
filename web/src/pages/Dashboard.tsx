import { Link } from 'react-router'
import { Bar, Kpi, Loading, PageHeader } from '../components/ui'
import { dateTime, money } from '../format'
import { useGet } from '../hooks'

interface Data {
  upcomingEvents: number; registrationsThisMonth: number; fillRate: number; hotLeads: number
  pipelinePence: number; wonPence: number
  events: { id: string; title: string; startAt: string; capacity: number; taken: number }[]
  activity: { id: string; description: string; createdAt: string; by: string | null }[]
}

export default function Dashboard() {
  const query = useGet<Data>('/dashboard')
  const d = query.data
  return (
    <>
      <PageHeader title="Dashboard">
        <Link className="btn" to="/import">Import</Link>
        <Link className="btn-primary" to="/events/new">New Event</Link>
      </PageHeader>
      {!d ? <Loading query={query} /> : (
        <>
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-3">
            <Kpi label="Upcoming events" value={d.upcomingEvents} />
            <Kpi label="Registrations this month" value={d.registrationsThisMonth} />
            <Kpi label="Fill rate" value={`${d.fillRate}%`} />
            <Kpi label="Hot leads" value={d.hotLeads} />
            <Kpi label="Open pipeline" value={money(d.pipelinePence)} />
            <Kpi label="Won" value={money(d.wonPence)} />
          </div>
          <div className="mt-6 grid gap-6 lg:grid-cols-2">
            <section className="card">
              <h2 className="mb-3 text-lg font-semibold">Next events</h2>
              {d.events.length === 0 && <p className="text-sm text-secondary">No published events coming up.</p>}
              <ul className="space-y-4">
                {d.events.map((e) => (
                  <li key={e.id}>
                    <div className="mb-1 flex justify-between gap-3 text-sm">
                      <Link className="link" to={`/events/${e.id}`}>{e.title}</Link>
                      <span className="text-secondary">{dateTime(e.startAt)} · {e.taken}/{e.capacity}</span>
                    </div>
                    <Bar value={e.taken} max={e.capacity} label={`${e.title} places taken`} />
                  </li>
                ))}
              </ul>
            </section>
            <section className="card">
              <h2 className="mb-3 text-lg font-semibold">Staff activity</h2>
              {d.activity.length === 0 && <p className="text-sm text-secondary">Nothing yet.</p>}
              <ul className="space-y-2 text-sm">
                {d.activity.map((a) => (
                  <li key={a.id}>
                    <strong>{a.by}</strong> · {a.description}
                    <span className="block text-secondary">{dateTime(a.createdAt)}</span>
                  </li>
                ))}
              </ul>
            </section>
          </div>
        </>
      )}
    </>
  )
}

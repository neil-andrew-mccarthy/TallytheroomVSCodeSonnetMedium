import { useDeferredValue, useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { ExportLinks, ErrorText, Loading, PageHeader, Select, Table, Warmth } from '../components/ui'
import { date, fullName } from '../format'
import { useAction, useGet } from '../hooks'
import type { EventRow, Warm } from '../types'

interface Row {
  id: string; firstName: string; lastName: string; email: string; company: string; tags: string[]
  warmthStatus: Warm; warmthScore: number; lastActivityAt: string; eventsAttended: number
}

export default function Contacts() {
  const [filters, setFilters] = useState({ q: '', warmth: '', tag: '', eventId: '', sort: 'name' })
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState<string[]>([])
  const [tag, setTag] = useState('')
  const deferred = useDeferredValue(filters)
  const params = Object.fromEntries(Object.entries(deferred).filter(([, v]) => v))
  const query = useGet<{ total: number; pageSize: number; rows: Row[]; tags: string[] }>(
    `/contacts?${new URLSearchParams({ ...params, page: String(page) })}`)
  const events = useGet<EventRow[]>('/events')
  const addTag = useAction(() => api('/contacts/tag', 'POST', { contactIds: selected, tag }), () => { setSelected([]); setTag('') })
  const change = (key: string, value: string) => { setFilters((f) => ({ ...f, [key]: value })); setPage(1); setSelected([]) }
  const data = query.data
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <>
      <PageHeader title="Contacts">
        <Link className="btn" to="/import">Import</Link>
        <ExportLinks resource="contacts" params={params} />
      </PageHeader>
      <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <label className="block text-sm font-medium">
          Search
          <input className="input mt-1" type="search" value={filters.q} onChange={(e) => change('q', e.target.value)} />
        </label>
        <Select label="Warmth" value={filters.warmth} onChange={(e) => change('warmth', e.target.value)}>
          <option value="">Any</option><option value="hot">Hot</option><option value="warm">Warm</option><option value="cold">Cold</option>
        </Select>
        <Select label="Tag" value={filters.tag} onChange={(e) => change('tag', e.target.value)}>
          <option value="">Any</option>
          {data?.tags.map((t) => <option key={t}>{t}</option>)}
        </Select>
        <Select label="Event" value={filters.eventId} onChange={(e) => change('eventId', e.target.value)}>
          <option value="">Any</option>
          {events.data?.map((e) => <option key={e.id} value={e.id}>{e.title} · {date(e.startAt)}</option>)}
        </Select>
        <Select label="Sort by" value={filters.sort} onChange={(e) => change('sort', e.target.value)}>
          <option value="name">Name</option><option value="score">Score</option><option value="activity">Last activity</option>
        </Select>
      </div>
      {selected.length > 0 && (
        <form className="mb-3 flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); addTag.mutate(undefined) }}>
          <label className="text-sm font-medium">
            Tag {selected.length} contact(s)
            <input className="input mt-1" value={tag} onChange={(e) => setTag(e.target.value)} required />
          </label>
          <button className="btn">Tag</button>
          <ErrorText error={addTag.error} />
        </form>
      )}
      {!data ? <Loading query={query} /> : (
        <>
          <Table head={['', 'Name', 'Company', 'Warmth', 'Events attended', 'Last activity']} empty="No contacts match.">
            {data.rows.map((c) => (
              <tr key={c.id}>
                <td>
                  <input type="checkbox" aria-label={`Select ${c.email}`} checked={selected.includes(c.id)}
                    onChange={(e) => setSelected((s) => (e.target.checked ? [...s, c.id] : s.filter((x) => x !== c.id)))} />
                </td>
                <td><Link className="link" to={`/contacts/${c.id}`}>{fullName(c)}</Link><div className="text-secondary">{c.email}</div></td>
                <td>{c.company}</td>
                <td><Warmth status={c.warmthStatus} /> <span className="text-secondary">{c.warmthScore}</span></td>
                <td>{c.eventsAttended}</td>
                <td>{date(c.lastActivityAt)}</td>
              </tr>
            ))}
          </Table>
          <div className="mt-3 flex items-center gap-3 text-sm">
            <button type="button" className="btn" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
            <span>Page {page} of {pages} · {data.total} contacts</span>
            <button type="button" className="btn" disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</button>
          </div>
        </>
      )}
    </>
  )
}

import { Link } from 'react-router'
import { api } from '../api'
import { ErrorText, Loading, PageHeader } from '../components/ui'
import { money, toPence } from '../format'
import { useAction, useGet } from '../hooks'
import type { TeamMember } from '../types'

interface Deal {
  id: string; contactId: string; contact: string; company: string; stage: string; valuePence: number
  assigneeId: string | null; sourceEvent: string | null
}

const stages = ['new', 'contacted', 'proposal', 'won', 'lost']

export default function Pipeline() {
  const query = useGet<Deal[]>('/deals')
  const team = useGet<TeamMember[]>('/team')
  const update = useAction(({ id, ...body }: { id: string; stage?: string; valuePence?: number; assigneeId?: string }) =>
    api(`/deals/${id}`, 'PATCH', body))
  if (!query.data) return <Loading query={query} />
  return (
    <>
      <PageHeader title="Pipeline" />
      <ErrorText error={update.error} />
      <div className="flex gap-3 overflow-x-auto pb-3">
        {stages.map((stage) => {
          const deals = query.data.filter((d) => d.stage === stage)
          return (
            <section key={stage} aria-label={stage} className="w-64 shrink-0 rounded-card bg-subtle p-3"
              onDragOver={(e) => e.preventDefault()}
              onDrop={(e) => {
                const id = e.dataTransfer.getData('text/plain')
                if (query.data.some((d) => d.id === id && d.stage !== stage)) update.mutate({ id, stage })
              }}>
              <h2 className="mb-2 flex justify-between text-sm font-semibold capitalize">
                {stage}<span className="text-secondary">{money(deals.reduce((t, d) => t + d.valuePence, 0))}</span>
              </h2>
              <ul className="space-y-2">
                {deals.map((d) => (
                  <li key={d.id} draggable className="card cursor-grab space-y-2 !p-3 text-sm"
                    onDragStart={(e) => e.dataTransfer.setData('text/plain', d.id)}>
                    <Link className="link" to={`/contacts/${d.contactId}`}>{d.contact}</Link>
                    <p className="text-secondary">{[d.company, d.sourceEvent].filter(Boolean).join(' · ')}</p>
                    <label className="block">
                      Value (£)
                      <input key={d.valuePence} className="input" type="number" min={0} defaultValue={d.valuePence / 100}
                        onBlur={(e) => toPence(e.target.value) !== d.valuePence && update.mutate({ id: d.id, valuePence: toPence(e.target.value) })} />
                    </label>
                    <label className="block">
                      Assignee
                      <select className="input" value={d.assigneeId ?? ''}
                        onChange={(e) => update.mutate({ id: d.id, assigneeId: e.target.value || '00000000-0000-0000-0000-000000000000' })}>
                        <option value="">Unassigned</option>
                        {team.data?.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
                      </select>
                    </label>
                    {/* The same move as dragging, for keyboard and touch. */}
                    <label className="block">
                      Stage
                      <select className="input capitalize" value={d.stage} onChange={(e) => update.mutate({ id: d.id, stage: e.target.value })}>
                        {stages.map((s) => <option key={s}>{s}</option>)}
                      </select>
                    </label>
                  </li>
                ))}
              </ul>
            </section>
          )
        })}
      </div>
    </>
  )
}

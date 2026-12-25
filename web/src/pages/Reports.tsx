import { useState } from 'react'
import { Link } from 'react-router'
import { Field } from '../components/Field'
import { Bar, ExportLinks, Loading, PageHeader, Table } from '../components/ui'
import { date, money } from '../format'
import { useGet } from '../hooks'
import type { Roi } from '../types'

export default function Reports() {
  const [range, setRange] = useState({ from: '', to: '' })
  const params = Object.fromEntries(Object.entries(range).filter(([, v]) => v))
  const query = useGet<Roi[]>(`/reports/events?${new URLSearchParams(params)}`)
  const rows = query.data ?? []
  const total = (pick: (r: Roi) => number) => rows.reduce((t, r) => t + pick(r), 0)
  const funnel = [
    ['Registered', total((r) => r.registered)], ['Attended', total((r) => r.attended)],
    ['Deals', total((r) => r.deals)], ['Won', total((r) => r.won)],
  ] as const
  return (
    <>
      <PageHeader title="Reports"><ExportLinks resource="reports" params={params} /></PageHeader>
      <div className="mb-5 flex flex-wrap gap-3">
        <Field label="From" name="from" type="date" value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} />
        <Field label="To" name="to" type="date" value={range.to} onChange={(e) => setRange({ ...range, to: e.target.value })} />
      </div>
      {!query.data ? <Loading query={query} /> : (
        <>
          <Table head={['Event', 'Date', 'Registered', 'Attended', 'Revenue', 'Costs', 'Net profit', 'Pipeline', 'Won', 'ROI']}
            empty="No published events in this range.">
            {rows.map((r) => (
              <tr key={r.eventId}>
                <td><Link className="link" to={`/events/${r.eventId}`}>{r.title}</Link></td>
                <td>{date(r.startAt)}</td>
                <td>{r.registered}</td>
                <td>{r.attended}</td>
                <td>{money(r.ticketRevenuePence)}</td>
                <td>{money(r.costsPence)}</td>
                <td className="font-semibold">{money(r.netProfitPence)}</td>
                <td>{money(r.pipelinePence)}</td>
                <td>{money(r.wonPence)}</td>
                <td>{r.roiPercent === null ? '—' : `${r.roiPercent}%`}</td>
              </tr>
            ))}
          </Table>
          <p className="mt-2 text-sm text-secondary">Net profit = ticket revenue + won deals − costs. ROI = net profit ÷ costs.</p>
          <section className="card mt-6 max-w-xl space-y-3">
            <h2 className="font-semibold">Conversion funnel</h2>
            {funnel.map(([name, value], i) => (
              <div key={name}>
                <p className="mb-1 text-sm">{name}: {value}{i > 0 && funnel[i - 1][1] > 0 && ` (${Math.round((value / funnel[i - 1][1]) * 100)}% of ${funnel[i - 1][0].toLowerCase()})`}</p>
                <Bar value={value} max={funnel[0][1]} label={name} />
              </div>
            ))}
          </section>
        </>
      )}
    </>
  )
}

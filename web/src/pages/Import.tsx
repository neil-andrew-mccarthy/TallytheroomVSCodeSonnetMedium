import { useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { ErrorText, PageHeader, Select, Table } from '../components/ui'
import { useAction } from '../hooks'

interface Preview { headers: string[]; mapping: Record<string, number>; fields: string[]; sample: string[][]; rowCount: number }
interface Summary { created: number; merged: number; skipped: number; skippedExamples: string[] }

const labels: Record<string, string> = {
  email: 'Email (required)', firstName: 'First name', lastName: 'Last name', fullName: 'Full name', phone: 'Phone',
  company: 'Company', jobTitle: 'Job title', dietaryNeeds: 'Dietary needs', tags: 'Tags or course', inHouse: 'In-house interest',
}

const body = (file: File, mapping?: Record<string, number>) => {
  const data = new FormData()
  data.append('file', file)
  if (mapping) data.append('mapping', JSON.stringify(mapping))
  return data
}

export function ImportAssistant() {
  const [file, setFile] = useState<File>()
  const [mapping, setMapping] = useState<Record<string, number>>({})
  const preview = useAction((f: File) => api<Preview>('/import/preview', 'POST', body(f)), (p) => setMapping(p.mapping))
  const commit = useAction(() => api<Summary>('/import/commit', 'POST', body(file!, mapping)))
  const p = preview.data

  if (commit.data) {
    const s = commit.data
    return (
      <div className="card space-y-3" role="status">
        <p className="text-lg font-semibold">{s.created} created · {s.merged} merged · {s.skipped} skipped</p>
        {s.skippedExamples.length > 0 && <ul className="text-sm text-secondary">{s.skippedExamples.map((x) => <li key={x}>{x}</li>)}</ul>}
        <Link className="link" to="/contacts">View contacts</Link>
      </div>
    )
  }
  return (
    <div className="space-y-4">
      <label className="block max-w-md text-sm font-medium">
        Excel (.xlsx) or CSV file
        <input className="input mt-1" type="file" accept=".csv,.xlsx"
          onChange={(e) => { const f = e.target.files?.[0]; if (f) { setFile(f); commit.reset(); preview.mutate(f) } }} />
      </label>
      <ErrorText error={preview.error} />
      {p && (
        <>
          <p className="text-sm">{p.rowCount} rows found. Check the columns, then import.</p>
          <div className="grid max-w-3xl gap-3 sm:grid-cols-2">
            {p.fields.map((field) => (
              <Select key={field} label={labels[field]} value={mapping[field] ?? ''}
                onChange={(e) => setMapping((m) => {
                  const next = { ...m }
                  if (e.target.value === '') delete next[field]
                  else next[field] = Number(e.target.value)
                  return next
                })}>
                <option value="">Not in this file</option>
                {p.headers.map((h, i) => <option key={i} value={i}>{h}</option>)}
              </Select>
            ))}
          </div>
          <Table head={p.headers}>
            {p.sample.map((row, i) => <tr key={i}>{p.headers.map((_, c) => <td key={c}>{row[c]}</td>)}</tr>)}
          </Table>
          <ErrorText error={commit.error} />
          <button type="button" className="btn-primary" disabled={commit.isPending || mapping.email === undefined} onClick={() => commit.mutate(undefined)}>
            {commit.isPending ? 'Importing…' : 'Import'}
          </button>
        </>
      )}
    </div>
  )
}

export default function Import() {
  return (
    <>
      <PageHeader title="Import contacts" />
      <ImportAssistant />
    </>
  )
}

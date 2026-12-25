import type { ReactNode, SelectHTMLAttributes, TextareaHTMLAttributes } from 'react'

export function PageHeader({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <header className="mb-6 flex flex-wrap items-center justify-between gap-3">
      <h1 className="text-2xl font-semibold">{title}</h1>
      <div className="flex flex-wrap items-center gap-2">{children}</div>
    </header>
  )
}

export function Loading({ query }: { query: { isError: boolean; error: unknown } }) {
  return query.isError ? (
    <p role="alert" className="text-status-hot">{(query.error as Error).message}</p>
  ) : (
    <p className="text-secondary">Loading…</p>
  )
}

export function ErrorText({ error }: { error: Error | null | undefined }) {
  return error ? <p role="alert" className="text-sm text-status-hot">{error.message}</p> : null
}

export function Warmth({ status }: { status: 'hot' | 'warm' | 'cold' }) {
  const styles = {
    hot: 'bg-status-hot-bg text-status-hot',
    warm: 'bg-status-warm-bg text-status-warm',
    cold: 'bg-status-cold-bg text-status-cold',
  }
  return <span className={`rounded-full px-2 py-0.5 text-xs font-semibold capitalize ${styles[status]}`}>{status}</span>
}

export function Kpi({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="card">
      <p className="text-[32px] leading-tight font-semibold">{value}</p>
      <p className="mt-1 text-sm text-secondary">{label}</p>
    </div>
  )
}

export function Bar({ value, max, label }: { value: number; max: number; label: string }) {
  return (
    <div role="meter" aria-label={label} aria-valuenow={value} aria-valuemin={0} aria-valuemax={max}
      className="h-2 w-full overflow-hidden rounded-full bg-subtle">
      <div className="bg-gradient-brand h-full" style={{ width: `${max ? Math.min(100, (value / max) * 100) : 0}%` }} />
    </div>
  )
}

export function Table({ head, children, empty }: { head: ReactNode[]; children: ReactNode[]; empty?: string }) {
  return (
    <div className="overflow-x-auto">
      <table className="table">
        <thead>
          <tr>{head.map((h, i) => <th key={i} scope="col">{h}</th>)}</tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
      {children.length === 0 && <p className="py-4 text-sm text-secondary">{empty ?? 'Nothing here yet.'}</p>}
    </div>
  )
}

export function Select({ label, children, ...props }: SelectHTMLAttributes<HTMLSelectElement> & { label: string }) {
  return (
    <label className="block text-sm font-medium">
      {label}
      <select className="input mt-1" {...props}>{children}</select>
    </label>
  )
}

export function TextArea({ label, ...props }: TextareaHTMLAttributes<HTMLTextAreaElement> & { label: string }) {
  return (
    <label className="block text-sm font-medium">
      {label}
      <textarea className="input mt-1 font-normal" rows={4} {...props} />
    </label>
  )
}

export function ExportLinks({ resource, params = {} }: { resource: string; params?: Record<string, string> }) {
  const url = (format: string) =>
    `/api/export/${resource}?${new URLSearchParams({ ...Object.fromEntries(Object.entries(params).filter(([, v]) => v)), format })}`
  return (
    <>
      <a className="btn" href={url('csv')} download>Export CSV</a>
      <a className="btn" href={url('xlsx')} download>Export Excel</a>
    </>
  )
}

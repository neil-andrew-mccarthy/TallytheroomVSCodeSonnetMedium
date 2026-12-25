import { useState, type FormEvent } from 'react'
import { useParams } from 'react-router'
import { api } from '../../api'
import { brandButton, EventContent, PublicLayout, type Block, type Brand, type Hero } from '../../components/PublicView'
import { ErrorText, Loading } from '../../components/ui'
import { money } from '../../format'
import { useAction, useGet } from '../../hooks'
import { predefinedFields, type FormConfig } from '../../types'

interface PageData {
  organisation: Brand; title: string; venue: string; capacity: number; pricePence: number; placesLeft: number
  date: string; start: string; end: string; open: boolean; hero: Hero; blocks: Block[]; form: FormConfig
}

export default function PublicEvent() {
  const { org, event } = useParams()
  const path = `/public/${org}/${event}`
  const page = useGet<PageData>(path)
  const [showForm, setShowForm] = useState(false)
  const [done, setDone] = useState<{ waitlisted: boolean }>()
  const register = useAction(
    (body: unknown) => api<{ waitlisted: boolean }>(`${path}/register`, 'POST', body),
    (result) => setDone(result),
  )

  if (!page.data) return <PublicLayout><Loading query={page} /></PublicLayout>
  const p = page.data
  const full = p.placesLeft === 0

  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    const data = new FormData(e.currentTarget)
    const fields = Object.fromEntries(['email', ...predefinedFields.map((f) => f.key)].map((k) => [k, String(data.get(k) ?? '')]))
    const answers = Object.fromEntries(p.form.questions.map((q) => [q.id, String(data.get(`q_${q.id}`) ?? '')]))
    register.mutate({ fields, answers, consent: data.get('consent') === 'on' })
  }

  const field = (name: string, label: string, required: boolean, type = 'text') => (
    <label key={name} className="block text-sm font-medium">
      {label}{!required && <span className="text-secondary"> (optional)</span>}
      <input className="input mt-1" name={name} type={type} required={required} />
      {register.fields[name] && <span className="text-status-hot">{register.fields[name].join(' ')}</span>}
    </label>
  )

  return (
    <PublicLayout brand={p.organisation}>
      <title>{`${p.title} · ${p.organisation.name}`}</title>
      <EventContent title={p.title} hero={p.hero} blocks={p.blocks}
        facts={`${p.date}, ${p.start}–${p.end} · ${p.venue}${p.pricePence ? ` · ${money(p.pricePence)}` : ' · Free'}`} />
      <div className="card mt-8">
        {done ? (
          <p role="status" className="font-medium">
            {done.waitlisted
              ? 'You are on the waitlist. We will email you if a place opens.'
              : 'You are booked. A confirmation is on its way to your inbox.'}
          </p>
        ) : !p.open ? (
          <p>Registration for this event is closed.</p>
        ) : (
          <>
            <p className="mb-3 font-medium">
              {full ? 'This event is full. Join the waitlist.' : `${p.placesLeft} of ${p.capacity} places left`}
            </p>
            {!showForm ? (
              <button type="button" className="w-full cursor-pointer rounded-card px-4 py-3 text-[19px] font-bold"
                style={brandButton(p.organisation.brandColour)} onClick={() => setShowForm(true)}>
                Register
              </button>
            ) : (
              <form onSubmit={submit} className="space-y-3">
                {field('email', 'Email', true, 'email')}
                {predefinedFields.filter((f) => p.form.fields[f.key]?.enabled)
                  .map((f) => field(f.key, f.label, p.form.fields[f.key].required, f.key === 'phone' ? 'tel' : 'text'))}
                {p.form.questions.map((q) =>
                  q.type === 'checkbox' ? (
                    <label key={q.id} className="flex gap-2 text-sm">
                      <input type="checkbox" name={`q_${q.id}`} value="Yes" required={q.required} />{q.label}
                    </label>
                  ) : (
                    <label key={q.id} className="block text-sm font-medium">
                      {q.label}
                      {q.type === 'dropdown' ? (
                        <select className="input mt-1" name={`q_${q.id}`} required={q.required} defaultValue="">
                          <option value="">Choose…</option>
                          {q.options?.map((o) => <option key={o}>{o}</option>)}
                        </select>
                      ) : (
                        <input className="input mt-1" name={`q_${q.id}`} required={q.required} />
                      )}
                    </label>
                  ),
                )}
                <label className="flex gap-2 text-sm">
                  <input type="checkbox" name="consent" required />
                  I agree that {p.organisation.name} may store these details and contact me about this and related courses.
                </label>
                <ErrorText error={register.error} />
                <button type="submit" disabled={register.isPending}
                  className="w-full cursor-pointer rounded-card px-4 py-3 text-[19px] font-bold"
                  style={brandButton(p.organisation.brandColour)}>
                  {full ? 'Join waitlist' : 'Register'}
                </button>
              </form>
            )}
          </>
        )}
      </div>
    </PublicLayout>
  )
}

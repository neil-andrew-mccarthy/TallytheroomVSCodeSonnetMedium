import { useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { api } from '../api'
import { Field } from '../components/Field'
import { brandButton, EventContent, type Block, type Hero } from '../components/PublicView'
import { ErrorText, Loading, PageHeader, Select, TextArea } from '../components/ui'
import type { Me } from '../auth'
import { money, toPence } from '../format'
import { useAction, useGet } from '../hooks'
import { predefinedFields, type FormConfig, type Question } from '../types'

interface Wording { type: string; subject: string; body: string }
interface Draft {
  title: string; startLocal: string; endLocal: string; venue: string; capacity: string; price: string
  noShowRecovery: boolean; hero: Hero; blocks: Block[]; form: FormConfig; emails: Wording[]
}
interface Saved {
  id: string; title: string; startLocal: string; endLocal: string; venue: string; capacity: number; pricePence: number
  noShowRecovery: boolean; hero: Hero; blocks: Block[]; form: FormConfig; status: string
}

const steps = ['Details', 'Page', 'Form', 'Emails']
const blockTypes = [
  ['description', 'Description'], ['agenda', 'Agenda'], ['trainer', 'Trainer bio'], ['location', 'Location'], ['faq', 'FAQ'],
]

export default function EventWizard({ me }: { me: Me }) {
  const { id } = useParams()
  const saved = useGet<Saved>(`/events/${id}`, !!id)
  const emails = useGet<Wording[]>(id ? `/email-templates?eventId=${id}` : '/email-templates')
  if ((id && !saved.data) || !emails.data) return <Loading query={id && !saved.data ? saved : emails} />
  return <Editor key={id ?? 'new'} me={me} saved={saved.data} wording={emails.data} />
}

function Editor({ me, saved, wording }: { me: Me; saved?: Saved; wording: Wording[] }) {
  const navigate = useNavigate()
  const [step, setStep] = useState(0)
  const [draftId, setDraftId] = useState(saved?.id)
  const [draft, setDraft] = useState<Draft>(() => ({
    title: saved?.title ?? '',
    startLocal: saved?.startLocal ?? '',
    endLocal: saved?.endLocal ?? '',
    venue: saved?.venue ?? '',
    capacity: String(saved?.capacity ?? 16),
    price: saved ? String(saved.pricePence / 100) : '0',
    noShowRecovery: saved?.noShowRecovery ?? false,
    hero: saved?.hero ?? { imageUrl: null, headline: '', subheadline: '' },
    blocks: saved?.blocks ?? [{ type: 'description', title: '', text: '' }],
    form: saved?.form ?? {
      fields: { firstName: { enabled: true, required: true }, lastName: { enabled: true, required: true }, company: { enabled: true, required: false } },
      questions: [],
    },
    emails: wording.filter((w) => w.type === 'confirmation' || w.type === 'reminder'),
  }))
  const set = <K extends keyof Draft>(key: K, value: Draft[K]) => setDraft((d) => ({ ...d, [key]: value }))

  const save = useAction(
    async (publish: boolean) => {
      const { price, capacity, ...rest } = draft
      const body = {
        ...rest,
        // Only reworded emails are saved to the event; the rest keep following the organisation's wording.
        emails: draft.emails.filter((e) => !wording.some((w) => w.type === e.type && w.subject === e.subject && w.body === e.body)),
        capacity: Number(capacity), pricePence: toPence(price),
        startLocal: draft.startLocal || null, endLocal: draft.endLocal || null,
      }
      let eventId = draftId
      if (eventId) await api(`/events/${eventId}`, 'PATCH', body)
      else {
        eventId = (await api<{ id: string }>('/events', 'POST', body)).id
        // Kept so that a failed publish does not create a second copy on retry.
        setDraftId(eventId)
      }
      if (publish) await api(`/events/${eventId}/publish`, 'POST')
      return eventId
    },
    (eventId) => navigate(`/events/${eventId}`),
  )
  const upload = useAction(
    (file: File) => {
      const data = new FormData()
      data.append('file', file)
      return api<{ url: string }>('/uploads', 'POST', data)
    },
    (result) => set('hero', { ...draft.hero, imageUrl: result.url }),
  )

  const setBlock = (i: number, change: Partial<Block>) =>
    set('blocks', draft.blocks.map((b, n) => (n === i ? { ...b, ...change } : b)))
  const setQuestion = (i: number, change: Partial<Question>) =>
    set('form', { ...draft.form, questions: draft.form.questions.map((q, n) => (n === i ? { ...q, ...change } : q)) })
  const setEmail = (i: number, change: Partial<Wording>) =>
    set('emails', draft.emails.map((e, n) => (n === i ? { ...e, ...change } : e)))

  const published = saved && saved.status !== 'draft'
  const errors = Object.values(save.fields).flat()

  return (
    <>
      <PageHeader title={saved ? 'Edit event' : 'New event'}>
        <button type="button" className="btn" disabled={save.isPending} onClick={() => save.mutate(false)}>
          {published ? 'Save changes' : 'Save Draft'}
        </button>
        {!published && (
          <button type="button" className="btn-primary" disabled={save.isPending} onClick={() => save.mutate(true)}>Publish</button>
        )}
      </PageHeader>
      {save.error && <p role="alert" className="mb-4 text-status-hot">{errors.length ? errors.join(' ') : save.error.message}</p>}
      <ol className="mb-6 flex flex-wrap gap-2">
        {steps.map((name, i) => (
          <li key={name}>
            <button type="button" className={`btn ${i === step ? 'border-link' : 'text-secondary'}`}
              aria-current={i === step ? 'step' : undefined} onClick={() => setStep(i)}>
              {i + 1}. {name}
            </button>
          </li>
        ))}
      </ol>
      <div className="grid gap-6 xl:grid-cols-2">
        <div className="space-y-4">
          {step === 0 && (
            <>
              <Field label="Title" name="title" value={draft.title} onChange={(e) => set('title', e.target.value)} />
              <div className="grid gap-4 sm:grid-cols-2">
                <Field label="Starts (UK time)" name="startLocal" type="datetime-local" value={draft.startLocal}
                  onChange={(e) => {
                    const start = e.target.value
                    // A day course by default: same date, seven hours later.
                    const end = start && !draft.endLocal
                      ? `${start.slice(0, 11)}${String(Math.min(23, Number(start.slice(11, 13)) + 7)).padStart(2, '0')}${start.slice(13)}`
                      : draft.endLocal
                    setDraft((d) => ({ ...d, startLocal: start, endLocal: end }))
                  }} />
                <Field label="Ends (UK time)" name="endLocal" type="datetime-local" value={draft.endLocal}
                  onChange={(e) => set('endLocal', e.target.value)} />
              </div>
              <Field label="Venue" name="venue" value={draft.venue} onChange={(e) => set('venue', e.target.value)} />
              <div className="grid gap-4 sm:grid-cols-2">
                <Field label="Capacity" name="capacity" type="number" min={1} value={draft.capacity}
                  onChange={(e) => set('capacity', e.target.value)} />
                <Field label="Ticket price (£)" name="price" type="number" min={0} step="0.01" value={draft.price}
                  onChange={(e) => set('price', e.target.value)} />
              </div>
              <label className="flex gap-2 text-sm">
                <input type="checkbox" checked={draft.noShowRecovery} onChange={(e) => set('noShowRecovery', e.target.checked)} />
                No-show recovery: offer no-shows the next date
              </label>
            </>
          )}
          {step === 1 && (
            <>
              <label className="block text-sm font-medium">
                Hero image (PNG, JPEG or WebP, up to 2 MB)
                <input className="input mt-1" type="file" accept="image/png,image/jpeg,image/webp"
                  onChange={(e) => e.target.files?.[0] && upload.mutate(e.target.files[0])} />
              </label>
              <ErrorText error={upload.error} />
              {draft.hero.imageUrl && (
                <button type="button" className="link text-sm" onClick={() => set('hero', { ...draft.hero, imageUrl: null })}>Remove image</button>
              )}
              <Field label="Headline" name="headline" value={draft.hero.headline ?? ''} placeholder={draft.title}
                onChange={(e) => set('hero', { ...draft.hero, headline: e.target.value })} />
              <Field label="Subheadline" name="subheadline" value={draft.hero.subheadline ?? ''}
                onChange={(e) => set('hero', { ...draft.hero, subheadline: e.target.value })} />
              {draft.blocks.map((block, i) => (
                <fieldset key={i} className="card space-y-3">
                  <legend className="px-1 text-sm font-semibold">{blockTypes.find((t) => t[0] === block.type)?.[1]}</legend>
                  <Field label="Heading (optional)" name={`block-${i}`} value={block.title ?? ''} onChange={(e) => setBlock(i, { title: e.target.value })} />
                  <TextArea label="Text" value={block.text ?? ''} onChange={(e) => setBlock(i, { text: e.target.value })} />
                  <button type="button" className="btn" onClick={() => set('blocks', draft.blocks.filter((_, n) => n !== i))}>Remove block</button>
                </fieldset>
              ))}
              <div className="flex flex-wrap gap-2">
                {blockTypes.map(([type, label]) => (
                  <button key={type} type="button" className="btn" onClick={() => set('blocks', [...draft.blocks, { type, title: '', text: '' }])}>
                    Add {label}
                  </button>
                ))}
              </div>
            </>
          )}
          {step === 2 && (
            <>
              <p className="text-sm text-secondary">Email and the GDPR consent box are always required.</p>
              <table className="table">
                <thead><tr><th>Field</th><th>Show</th><th>Required</th></tr></thead>
                <tbody>
                  {predefinedFields.map(({ key, label }) => {
                    const setting = draft.form.fields[key] ?? { enabled: false, required: false }
                    const change = (c: Partial<typeof setting>) =>
                      set('form', { ...draft.form, fields: { ...draft.form.fields, [key]: { ...setting, ...c } } })
                    return (
                      <tr key={key}>
                        <td>{label}</td>
                        <td><input type="checkbox" aria-label={`Show ${label}`} checked={setting.enabled} onChange={(e) => change({ enabled: e.target.checked })} /></td>
                        <td><input type="checkbox" aria-label={`Require ${label}`} checked={setting.required} disabled={!setting.enabled} onChange={(e) => change({ required: e.target.checked })} /></td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
              {draft.form.questions.map((q, i) => (
                <fieldset key={q.id} className="card space-y-3">
                  <legend className="px-1 text-sm font-semibold">Question {i + 1}</legend>
                  <Field label="Question" name={`q-${i}`} value={q.label} onChange={(e) => setQuestion(i, { label: e.target.value })} />
                  <Select label="Type" value={q.type} onChange={(e) => setQuestion(i, { type: e.target.value as Question['type'] })}>
                    <option value="text">Text</option>
                    <option value="dropdown">Dropdown</option>
                    <option value="checkbox">Checkbox</option>
                  </Select>
                  {q.type === 'dropdown' && (
                    <TextArea label="Options, one per line" value={(q.options ?? []).join('\n')}
                      onChange={(e) => setQuestion(i, { options: e.target.value.split('\n') })} />
                  )}
                  <label className="flex gap-2 text-sm">
                    <input type="checkbox" checked={q.required} onChange={(e) => setQuestion(i, { required: e.target.checked })} />Required
                  </label>
                  <label className="flex gap-2 text-sm">
                    <input type="checkbox" checked={q.inHouseInterest} onChange={(e) => setQuestion(i, { inHouseInterest: e.target.checked })} />
                    A “yes” means they are interested in in-house training
                  </label>
                  <button type="button" className="btn"
                    onClick={() => set('form', { ...draft.form, questions: draft.form.questions.filter((_, n) => n !== i) })}>
                    Remove question
                  </button>
                </fieldset>
              ))}
              <button type="button" className="btn"
                onClick={() => set('form', {
                  ...draft.form,
                  questions: [...draft.form.questions, { id: crypto.randomUUID().slice(0, 8), label: '', type: 'text', options: null, required: false, inHouseInterest: false }],
                })}>
                Add question
              </button>
            </>
          )}
          {step === 3 && (
            <>
              <p className="text-sm text-secondary">
                Tags you can use: {'{{first_name}} {{event_title}} {{event_date}} {{event_time}} {{venue}} {{cancel_link}} {{organisation}}'}
              </p>
              {draft.emails.map((email, i) => (
                <fieldset key={email.type} className="card space-y-3">
                  <legend className="px-1 text-sm font-semibold capitalize">{email.type}</legend>
                  <Field label="Subject" name={`subject-${email.type}`} value={email.subject} onChange={(e) => setEmail(i, { subject: e.target.value })} />
                  <TextArea label="Message" rows={10} value={email.body} onChange={(e) => setEmail(i, { body: e.target.value })} />
                </fieldset>
              ))}
            </>
          )}
          <div className="flex gap-2">
            {step > 0 && <button type="button" className="btn" onClick={() => setStep(step - 1)}>Back</button>}
            {step < 3 && <button type="button" className="btn" onClick={() => setStep(step + 1)}>Next</button>}
          </div>
        </div>
        <aside aria-label="Live preview" className="h-fit max-w-[640px] rounded-card border border-border p-5">
          <p className="mb-3 text-sm text-secondary">Preview · {me.organisation.name}</p>
          <EventContent title={draft.title || 'Your event title'} hero={draft.hero} blocks={draft.blocks}
            facts={[draft.startLocal.replace('T', ' '), draft.venue, toPence(draft.price) ? money(toPence(draft.price)) : 'Free'].filter(Boolean).join(' · ')} />
          <div className="mt-6 rounded-card px-4 py-3 text-center font-bold" style={brandButton(me.organisation.brandColour)}>Register</div>
        </aside>
      </div>
    </>
  )
}

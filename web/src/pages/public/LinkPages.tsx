import { useState, type FormEvent } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { api } from '../../api'
import { Field } from '../../components/Field'
import { Logo } from '../../components/Logo'
import { brandButton, PublicLayout, type Brand } from '../../components/PublicView'
import { ErrorText, Loading } from '../../components/ui'
import { useAction, useGet } from '../../hooks'

interface LinkData {
  organisation: Brand; title: string; date: string; start: string; venue: string; status: string; firstName: string
  offerOpen: boolean; next: { title: string; date: string; start: string; venue: string } | null; feedbackGiven: boolean
}

/** Cancel, claim, rebook and feedback: one booking, one button. */
export function LinkPage({ action }: { action: 'cancel' | 'claim' | 'rebook' | 'feedback' }) {
  const { token } = useParams()
  const link = useGet<LinkData>(`/public/link/${token}`)
  const [done, setDone] = useState('')
  const [rating, setRating] = useState(5)
  const [comment, setComment] = useState('')
  const run = useAction(
    () => api<{ waitlisted?: boolean }>(`/public/${action}/${token}`, 'POST', action === 'feedback' ? { rating, comment } : undefined),
    (result) =>
      setDone({
        cancel: 'Your booking is cancelled.',
        claim: 'The place is yours. A confirmation is on its way.',
        rebook: result?.waitlisted ? 'That date is full, so you are on its waitlist.' : 'You are booked. A confirmation is on its way.',
        feedback: 'Thank you for your feedback.',
      }[action]),
  )
  if (!link.data) return <PublicLayout><Loading query={link} /></PublicLayout>
  const d = link.data

  const view = {
    cancel: {
      heading: 'Cancel your booking', button: 'Cancel my booking',
      blocked: d.status === 'cancelled' ? 'This booking is already cancelled.' : ['attended', 'noShow'].includes(d.status) ? 'This event has taken place.' : '',
    },
    claim: {
      heading: 'Claim your place', button: 'Claim my place',
      blocked: d.status === 'registered' ? 'You already have a place.' : d.offerOpen ? '' : 'This offer has expired.',
    },
    rebook: {
      heading: 'Book the next date', button: 'Book my place',
      blocked: d.status !== 'noShow' ? 'This link is not needed any more.' : d.next ? '' : 'There is no later date to book yet.',
    },
    feedback: {
      heading: 'How was it?', button: 'Send feedback',
      blocked: d.feedbackGiven ? 'You have already sent feedback. Thank you.' : d.status === 'attended' ? '' : 'Feedback is for people who attended.',
    },
  }[action]
  const shown = action === 'rebook' && d.next ? d.next : d

  return (
    <PublicLayout brand={d.organisation}>
      <div className="card space-y-4">
        <h1 className="text-2xl font-semibold">{view.heading}</h1>
        <p><strong>{shown.title}</strong><br />{shown.date} at {shown.start} · {shown.venue}</p>
        {done || view.blocked ? (
          <p role="status">{done || view.blocked}</p>
        ) : (
          <>
            {action === 'feedback' && (
              <>
                <label className="block text-sm font-medium">
                  Rating (5 is best)
                  <select className="input mt-1" value={rating} onChange={(e) => setRating(Number(e.target.value))}>
                    {[5, 4, 3, 2, 1].map((n) => <option key={n}>{n}</option>)}
                  </select>
                </label>
                <label className="block text-sm font-medium">
                  Comments (optional)
                  <textarea className="input mt-1" rows={4} value={comment} onChange={(e) => setComment(e.target.value)} />
                </label>
              </>
            )}
            <ErrorText error={run.error} />
            <button type="button" className="w-full cursor-pointer rounded-card px-4 py-3 text-[19px] font-bold"
              style={brandButton(d.organisation.brandColour)} disabled={run.isPending} onClick={() => run.mutate(undefined)}>
              {view.button}
            </button>
          </>
        )}
      </div>
    </PublicLayout>
  )
}

export function Unsubscribe() {
  const { token } = useParams()
  const run = useAction(() => api(`/public/unsubscribe/${token}`, 'POST'))
  return (
    <PublicLayout>
      <div className="card space-y-4">
        <h1 className="text-2xl font-semibold">Unsubscribe</h1>
        {run.isSuccess ? (
          <p role="status">You will not receive any more invitations. Emails about your bookings will still arrive.</p>
        ) : (
          <>
            <p>Stop receiving course invitations and follow-ups.</p>
            <ErrorText error={run.error} />
            <button type="button" className="btn-primary w-full" onClick={() => run.mutate(undefined)}>Unsubscribe</button>
          </>
        )}
      </div>
    </PublicLayout>
  )
}

/** Accepting a team invitation or choosing a new password. */
export function TokenPage() {
  const { token } = useParams()
  const navigate = useNavigate()
  const client = useQueryClient()
  const info = useGet<{ email: string; organisation: string; invite: boolean }>(`/auth/token/${token}`)
  const save = useAction(
    (password: string) => api(`/auth/token/${token}`, 'POST', { password }),
    async () => {
      await client.resetQueries({ queryKey: ['me'] })
      navigate('/')
    },
  )
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    save.mutate(String(new FormData(e.currentTarget).get('password')))
  }
  return (
    <PublicLayout>
      <div className="card space-y-4">
        <Logo />
        {!info.data ? <Loading query={info} /> : (
          <form onSubmit={submit} className="space-y-4">
            <h1 className="text-2xl font-semibold">{info.data.invite ? `Join ${info.data.organisation}` : 'Choose a new password'}</h1>
            <p className="text-secondary">{info.data.email}</p>
            <Field label="Password" name="password" type="password" autoComplete="new-password"
              hint="At least 10 characters." errors={save.fields.password} />
            {!save.fields.password && <ErrorText error={save.error} />}
            <button className="btn-primary w-full" disabled={save.isPending}>Save password</button>
          </form>
        )}
      </div>
    </PublicLayout>
  )
}

export function ForgotPassword() {
  const send = useAction((email: string) => api('/auth/forgot', 'POST', { email }))
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    send.mutate(String(new FormData(e.currentTarget).get('email')))
  }
  return (
    <PublicLayout>
      <div className="card space-y-4">
        <Logo />
        <h1 className="text-2xl font-semibold">Reset your password</h1>
        {send.isSuccess ? (
          <p role="status">If that address has an account, a reset link is on its way.</p>
        ) : (
          <form onSubmit={submit} className="space-y-4">
            <Field label="Email" name="email" type="email" required />
            <ErrorText error={send.error} />
            <button className="btn-primary w-full">Send reset link</button>
          </form>
        )}
        <a className="link text-sm" href="/login">Back to log in</a>
      </div>
    </PublicLayout>
  )
}

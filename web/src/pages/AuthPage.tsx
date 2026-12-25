import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api, ApiError } from '../api'
import type { Me } from '../auth'
import { Field } from '../components/Field'
import { Logo } from '../components/Logo'

const toSlug = (value: string) =>
  value.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 50)

export function AuthPage({ mode }: { mode: 'login' | 'signup' }) {
  const signup = mode === 'signup'
  const queryClient = useQueryClient()
  const [organisationName, setOrganisationName] = useState('')
  const [slug, setSlug] = useState<string>()
  const currentSlug = slug ?? toSlug(organisationName)

  const submit = useMutation({
    mutationFn: (body: Record<string, unknown>) =>
      api<Me>(signup ? '/auth/register' : '/auth/login', 'POST', body),
    // The signed-in routes take over from here: /signup leads to onboarding, /login to the dashboard.
    onSuccess: (me) => queryClient.setQueryData(['me'], me),
  })
  const error = submit.error instanceof ApiError ? submit.error : null
  const fields = error?.fields ?? {}

  function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    submit.mutate(Object.fromEntries(new FormData(event.currentTarget)))
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-subtle p-4">
      <div className="w-full max-w-sm overflow-hidden rounded-card border border-border bg-white">
        <div className="bg-gradient-brand h-1.5" />
        <div className="space-y-6 p-8">
          <Logo />
          <h1 className="text-2xl font-semibold">{signup ? 'Create your account' : 'Log in'}</h1>
          <form key={mode} onSubmit={onSubmit} noValidate className="space-y-4">
            {signup && (
              <>
                <Field label="Organisation name" name="organisationName" autoComplete="organization"
                  value={organisationName} onChange={(e) => setOrganisationName(e.target.value)}
                  errors={fields.organisationName} />
                <Field label="Web address" name="slug" value={currentSlug}
                  onChange={(e) => setSlug(e.target.value)} errors={fields.slug}
                  hint={`Your event pages will be at /e/${currentSlug || 'your-company'}/…`} />
                <Field label="Your name" name="name" autoComplete="name" errors={fields.name} />
              </>
            )}
            <Field label="Email" name="email" type="email" autoComplete="email" errors={fields.email} />
            <Field label="Password" name="password" type="password"
              autoComplete={signup ? 'new-password' : 'current-password'} errors={fields.password}
              hint={signup ? 'At least 10 characters.' : undefined} />
            {submit.error && !Object.keys(fields).length && (
              <p role="alert" className="text-sm text-status-hot">{submit.error.message}</p>
            )}
            <button type="submit" className="btn-primary w-full" disabled={submit.isPending}>
              {signup ? 'Create account' : 'Log in'}
            </button>
          </form>
          {!signup && <p className="text-sm"><Link className="link" to="/forgot">Forgotten your password?</Link></p>}
          <p className="text-sm text-secondary">
            {signup ? 'Already have an account? ' : 'New to TallyTheRoom? '}
            <Link className="link" to={signup ? '/login' : '/signup'}>
              {signup ? 'Log in' : 'Create an account'}
            </Link>
          </p>
        </div>
      </div>
    </main>
  )
}

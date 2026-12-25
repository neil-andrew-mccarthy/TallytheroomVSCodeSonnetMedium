import type { FormEvent } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { api } from '../api'
import type { Me } from '../auth'
import { Field } from '../components/Field'
import { ErrorText, Loading, PageHeader, Select, Table, TextArea } from '../components/ui'
import { useAction, useGet } from '../hooks'
import type { TeamMember } from '../types'

interface Org { id: string; name: string; slug: string; brandColour: string; logoUrl: string | null; senderName: string }

export function BrandForm({ onSaved, full = true }: { onSaved?: () => void; full?: boolean }) {
  const query = useGet<Org>('/org')
  const client = useQueryClient()
  const save = useAction((body: object) => api('/org', 'PATCH', body), () => {
    client.invalidateQueries({ queryKey: ['me'] })
    onSaved?.()
  })
  const upload = useAction(async (file: File) => {
    const data = new FormData()
    data.append('file', file)
    const { url } = await api<{ url: string }>('/uploads', 'POST', data)
    await api('/org', 'PATCH', { logoUrl: url })
  })
  const org = query.data
  if (!org) return <Loading query={query} />
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    save.mutate(Object.fromEntries(new FormData(e.currentTarget)))
  }
  return (
    <form onSubmit={submit} className="space-y-3">
      {full && (
        <>
          <Field label="Organisation name" name="name" defaultValue={org.name} errors={save.fields.name} />
          <Field label="Web address" name="slug" defaultValue={org.slug} errors={save.fields.slug} hint="Changing this breaks links you have already shared." />
          <Field label="Sender name on emails" name="senderName" defaultValue={org.senderName} errors={save.fields.senderName} />
        </>
      )}
      <Field label="Brand colour" name="brandColour" type="color" defaultValue={org.brandColour} />
      <label className="block text-sm font-medium">
        Logo (PNG, JPEG or WebP)
        <input className="input mt-1" type="file" accept="image/png,image/jpeg,image/webp"
          onChange={(e) => e.target.files?.[0] && upload.mutate(e.target.files[0])} />
      </label>
      {org.logoUrl && <img src={org.logoUrl} alt="Your logo" className="h-12 w-auto" />}
      <ErrorText error={save.error ?? upload.error} />
      {save.isSuccess && <p role="status" className="text-sm">Saved.</p>}
      <button className="btn-primary" disabled={save.isPending}>Save</button>
    </form>
  )
}

export default function Settings({ me }: { me: Me }) {
  const team = useGet<TeamMember[]>('/team')
  const emails = useGet<{ type: string; subject: string; body: string }[]>('/email-templates')
  const invite = useAction(
    (form: HTMLFormElement) => api<{ link: string }>('/team/invite', 'POST', Object.fromEntries(new FormData(form))),
    (_, form) => form.reset(),
  )
  const saveEmail = useAction((body: object) => api('/email-templates', 'PUT', body))
  const admin = me.role === 'admin'
  return (
    <>
      <PageHeader title="Settings" />
      <div className="grid gap-6 xl:grid-cols-2">
        <section className="card">
          <h2 className="mb-3 text-lg font-semibold">Organisation</h2>
          {admin ? <BrandForm /> : <p className="text-secondary">Only an admin can change organisation settings.</p>}
        </section>
        <section className="card">
          <h2 className="mb-3 text-lg font-semibold">Team</h2>
          <Table head={['Name', 'Email', 'Role']}>
            {(team.data ?? []).map((u) => <tr key={u.id}><td>{u.name}</td><td>{u.email}</td><td className="capitalize">{u.role}</td></tr>)}
          </Table>
          {admin && (
            <form className="mt-4 space-y-3" onSubmit={(e) => { e.preventDefault(); invite.mutate(e.currentTarget) }}>
              <Field label="Name" name="name" required />
              <Field label="Email" name="email" type="email" required />
              <Select label="Role" name="role"><option value="staff">Staff</option><option value="admin">Admin</option></Select>
              <button className="btn">Invite</button>
              <ErrorText error={invite.error} />
              {invite.data && <p role="status" className="text-sm break-all">Invitation emailed. You can also share this link: {invite.data.link}</p>}
            </form>
          )}
        </section>
        {admin && (
          <section className="card xl:col-span-2">
            <h2 className="mb-1 text-lg font-semibold">Email templates</h2>
            <p className="mb-3 text-sm text-secondary">Defaults for every event. An event can override them.</p>
            {saveEmail.isSuccess && <p role="status" className="mb-2 text-sm">Saved.</p>}
            <ErrorText error={saveEmail.error} />
            <div className="space-y-2">
              {emails.data?.filter((t) => t.type !== 'invite').map((t) => (
                <details key={t.type} className="rounded-card border border-border p-3">
                  <summary className="cursor-pointer font-medium">{t.type.replace(/([A-Z])/g, ' $1').replace(/^./, (c) => c.toUpperCase())}</summary>
                  <form className="mt-3 space-y-3" onSubmit={(e) => { e.preventDefault(); saveEmail.mutate({ type: t.type, ...Object.fromEntries(new FormData(e.currentTarget)) }) }}>
                    <Field label="Subject" name="subject" defaultValue={t.subject} />
                    <TextArea label="Message" name="body" rows={8} defaultValue={t.body} />
                    <button className="btn">Save</button>
                  </form>
                </details>
              ))}
            </div>
          </section>
        )}
      </div>
    </>
  )
}

import { Navigate, Route, Routes } from 'react-router'
import { useMe } from './auth'
import { AppShell } from './pages/AppShell'
import { AuthPage } from './pages/AuthPage'
import Campaigns from './pages/Campaigns'
import ContactDetail from './pages/ContactDetail'
import Contacts from './pages/Contacts'
import Dashboard from './pages/Dashboard'
import EventDetail from './pages/EventDetail'
import Events from './pages/Events'
import EventWizard from './pages/EventWizard'
import Import from './pages/Import'
import Onboarding from './pages/Onboarding'
import Pipeline from './pages/Pipeline'
import Reports from './pages/Reports'
import Settings from './pages/Settings'
import Templates from './pages/Templates'

export default function StaffApp() {
  const { data: me, isPending, isError } = useMe()

  if (isPending) return <p className="p-6 text-secondary">Loading…</p>
  if (isError) return <p role="alert" className="p-6">Cannot reach TallyTheRoom. Refresh to try again.</p>

  if (!me) {
    return (
      <Routes>
        <Route path="/login" element={<AuthPage mode="login" />} />
        <Route path="/signup" element={<AuthPage mode="signup" />} />
        <Route path="*" element={<Navigate to="/login" replace />} />
      </Routes>
    )
  }

  return (
    <Routes>
      <Route element={<AppShell me={me} />}>
        <Route path="/" element={<Dashboard />} />
        <Route path="/onboarding" element={<Onboarding />} />
        <Route path="/events" element={<Events />} />
        <Route path="/events/new" element={<EventWizard me={me} />} />
        <Route path="/events/:id" element={<EventDetail />} />
        <Route path="/events/:id/edit" element={<EventWizard me={me} />} />
        <Route path="/templates" element={<Templates />} />
        <Route path="/contacts" element={<Contacts />} />
        <Route path="/contacts/:id" element={<ContactDetail />} />
        <Route path="/import" element={<Import />} />
        <Route path="/pipeline" element={<Pipeline />} />
        <Route path="/campaigns" element={<Campaigns />} />
        <Route path="/reports" element={<Reports />} />
        <Route path="/settings" element={<Settings me={me} />} />
      </Route>
      <Route path="/signup" element={<Navigate to="/onboarding" replace />} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}

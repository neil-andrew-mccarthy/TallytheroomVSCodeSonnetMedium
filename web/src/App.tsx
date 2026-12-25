import { lazy, Suspense } from 'react'
import { Route, Routes } from 'react-router'
import PublicEvent from './pages/public/PublicEvent'
import { ForgotPassword, LinkPage, TokenPage, Unsubscribe } from './pages/public/LinkPages'

// Loaded on demand, so the public booking page stays small and fast.
const StaffApp = lazy(() => import('./StaffApp'))

export default function App() {
  return (
    <Suspense fallback={<p className="p-6 text-secondary">Loading…</p>}>
      <Routes>
        <Route path="/e/:org/:event" element={<PublicEvent />} />
        {(['cancel', 'claim', 'rebook', 'feedback'] as const).map((action) => (
          <Route key={action} path={`/${action}/:token`} element={<LinkPage action={action} />} />
        ))}
        <Route path="/unsubscribe/:token" element={<Unsubscribe />} />
        <Route path="/invite/:token" element={<TokenPage />} />
        <Route path="/reset/:token" element={<TokenPage />} />
        <Route path="/forgot" element={<ForgotPassword />} />
        <Route path="*" element={<StaffApp />} />
      </Routes>
    </Suspense>
  )
}

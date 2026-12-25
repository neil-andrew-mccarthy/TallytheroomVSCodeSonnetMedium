import { useMutation, useQueryClient } from '@tanstack/react-query'
import { NavLink, Outlet } from 'react-router'
import { api } from '../api'
import type { Me } from '../auth'
import { Logo } from '../components/Logo'
import { sections } from '../sections'

export function AppShell({ me }: { me: Me }) {
  const queryClient = useQueryClient()
  const logout = useMutation({
    mutationFn: () => api('/auth/logout', 'POST'),
    onSuccess: () => {
      // Drop every cached record so the next person on this browser sees none of it.
      queryClient.setQueryData(['me'], null)
      queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== 'me' })
    },
  })

  return (
    <div className="flex min-h-screen flex-col md:flex-row">
      <aside className="flex shrink-0 flex-col border-border bg-subtle p-3 max-md:border-b md:w-56 md:border-r">
        <div className="px-3 py-2">
          <Logo />
        </div>
        <nav aria-label="Main" className="mt-3 flex gap-1 overflow-x-auto md:flex-col">
          {sections.map((section) => (
            <NavLink key={section.path} to={section.path} end={section.path === '/'}
              className={({ isActive }) =>
                `relative rounded-card px-3 py-2 text-sm font-medium ${isActive ? 'bg-white text-text' : 'text-secondary'}`
              }>
              {({ isActive }) => (
                <>
                  {isActive && <span className="bg-gradient-brand absolute inset-y-1.5 left-0 w-1 rounded-full" />}
                  {section.label}
                </>
              )}
            </NavLink>
          ))}
        </nav>
        <div className="mt-3 px-3 text-sm md:mt-auto">
          <p className="font-medium">{me.name}</p>
          <p className="text-secondary">{me.organisation.name}</p>
          <button type="button" className="link mt-1 cursor-pointer" onClick={() => logout.mutate()}>
            Log out
          </button>
          {logout.isError && <p role="alert" className="text-status-hot">{logout.error.message}</p>}
        </div>
      </aside>
      <main className="flex-1 p-6 md:p-10">
        <Outlet />
      </main>
    </div>
  )
}

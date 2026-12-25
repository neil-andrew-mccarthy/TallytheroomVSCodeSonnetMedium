import { useQuery } from '@tanstack/react-query'
import { api, ApiError } from './api'

export interface Me {
  id: string
  name: string
  email: string
  role: 'admin' | 'staff'
  organisation: { id: string; name: string; slug: string; brandColour: string }
}

/** The signed-in user, or null when signed out. */
export function useMe() {
  return useQuery({
    queryKey: ['me'],
    queryFn: () =>
      api<Me>('/auth/me').catch((error) => {
        if (error instanceof ApiError && error.status === 401) return null
        throw error
      }),
    retry: false,
    staleTime: 60_000,
  })
}

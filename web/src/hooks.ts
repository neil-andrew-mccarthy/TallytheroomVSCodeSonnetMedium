import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from './api'

export const useGet = <T>(path: string, enabled = true) =>
  useQuery({ queryKey: [path], queryFn: () => api<T>(path), enabled })

/** A change to the server. Everything on screen is refetched afterwards, so figures never go stale. */
export function useAction<TInput, TResult = unknown>(
  run: (input: TInput) => Promise<TResult>,
  onDone?: (result: TResult, input: TInput) => void,
) {
  const client = useQueryClient()
  const mutation = useMutation({
    mutationFn: run,
    onSuccess: async (result, input) => {
      await client.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'me' })
      onDone?.(result, input)
    },
  })
  const error = mutation.error instanceof ApiError ? mutation.error : mutation.error ? new ApiError(0, mutation.error.message) : null
  return { ...mutation, error, fields: error?.fields ?? {} }
}

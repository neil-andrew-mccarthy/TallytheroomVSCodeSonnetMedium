export class ApiError extends Error {
  status: number
  fields: Record<string, string[]>

  constructor(status: number, message: string, fields: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fields = fields
  }
}

export async function api<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const isForm = body instanceof FormData
  const response = await fetch(`/api${path}`, {
    method,
    headers: {
      'X-TTR-Request': '1',
      ...(body === undefined || isForm ? {} : { 'Content-Type': 'application/json' }),
    },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
  })

  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    const message =
      response.status === 429
        ? 'Too many attempts. Wait a minute and try again.'
        : (problem?.detail ?? 'Something went wrong. Please try again.')
    throw new ApiError(response.status, message, problem?.errors)
  }

  return response.status === 204 ? (undefined as T) : response.json()
}

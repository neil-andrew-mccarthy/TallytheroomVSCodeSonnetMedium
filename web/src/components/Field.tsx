import type { InputHTMLAttributes } from 'react'

type Props = InputHTMLAttributes<HTMLInputElement> & {
  label: string
  name: string
  errors?: string[]
  hint?: string
}

export function Field({ label, errors, hint, ...input }: Props) {
  const messageId = `${input.name}-message`
  return (
    <div>
      <label htmlFor={input.name} className="mb-1 block text-sm font-medium">
        {label}
      </label>
      <input
        id={input.name}
        className="input"
        aria-invalid={errors ? true : undefined}
        aria-describedby={errors || hint ? messageId : undefined}
        {...input}
      />
      {(errors || hint) && (
        <p id={messageId} className={`mt-1 text-sm ${errors ? 'text-status-hot' : 'text-secondary'}`}>
          {errors ? errors.join(' ') : hint}
        </p>
      )}
    </div>
  )
}

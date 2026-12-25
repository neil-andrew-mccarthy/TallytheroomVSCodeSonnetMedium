import { useState } from 'react'
import { useNavigate } from 'react-router'
import { PageHeader } from '../components/ui'
import { ImportAssistant } from './Import'
import { BrandForm } from './Settings'

const steps = ['Brand', 'Import your history', 'First event']

export default function Onboarding() {
  const [step, setStep] = useState(0)
  const navigate = useNavigate()
  return (
    <div className="max-w-3xl">
      <PageHeader title={`Welcome · ${steps[step]}`}>
        <span className="text-sm text-secondary">Step {step + 1} of 3</span>
      </PageHeader>
      {step === 0 && <BrandForm full={false} onSaved={() => setStep(1)} />}
      {step === 1 && <ImportAssistant />}
      {step === 2 && <p>Create your first course. It takes four short steps.</p>}
      <div className="mt-6 flex gap-2">
        {step < 2 ? (
          <button type="button" className="btn" onClick={() => setStep(step + 1)}>{step === 1 ? 'Continue' : 'Skip'}</button>
        ) : (
          <>
            <button type="button" className="btn-primary" onClick={() => navigate('/events/new')}>Create first event</button>
            <button type="button" className="btn" onClick={() => navigate('/')}>Later</button>
          </>
        )}
      </div>
    </div>
  )
}

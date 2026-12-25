export const predefinedFields = [
  { key: 'firstName', label: 'First name' },
  { key: 'lastName', label: 'Last name' },
  { key: 'phone', label: 'Phone' },
  { key: 'jobTitle', label: 'Job title' },
  { key: 'company', label: 'Company' },
  { key: 'dietaryNeeds', label: 'Dietary needs' },
]

export interface Question {
  id: string; label: string; type: 'text' | 'dropdown' | 'checkbox'
  options: string[] | null; required: boolean; inHouseInterest: boolean
}

export interface FormConfig {
  fields: Record<string, { enabled: boolean; required: boolean }>
  questions: Question[]
}

export type Warm = 'hot' | 'warm' | 'cold'

export interface EventRow {
  id: string; title: string; slug: string; startAt: string; endAt: string; venue: string
  capacity: number; status: 'draft' | 'published' | 'closed'; registered: number; revenuePence: number
}

export interface Roi {
  eventId: string; title: string; startAt: string; capacity: number; paidCount: number; ticketRevenuePence: number
  costsPence: number; netProfitPence: number; pipelinePence: number; wonPence: number; roiPercent: number | null
  registered: number; attended: number; deals: number; won: number
}

export interface TeamMember { id: string; name: string; email: string; role: 'admin' | 'staff' }

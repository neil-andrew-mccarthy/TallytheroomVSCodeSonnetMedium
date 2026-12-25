export const money = (pence: number) =>
  new Intl.NumberFormat('en-GB', { style: 'currency', currency: 'GBP' }).format(pence / 100)

export const toPence = (pounds: string) => Math.round(Number(pounds || 0) * 100)

const zone = 'Europe/London'
export const date = (iso: string) => new Date(iso).toLocaleDateString('en-GB', { timeZone: zone })
export const dateTime = (iso: string) =>
  new Date(iso).toLocaleString('en-GB', { timeZone: zone, dateStyle: 'short', timeStyle: 'short' })

export const fullName = (p: { firstName: string; lastName: string; email: string }) =>
  `${p.firstName} ${p.lastName}`.trim() || p.email

export const statusLabel: Record<string, string> = {
  registered: 'Registered',
  waitlisted: 'Waitlisted',
  cancelled: 'Cancelled',
  attended: 'Attended',
  noShow: 'No-show',
}

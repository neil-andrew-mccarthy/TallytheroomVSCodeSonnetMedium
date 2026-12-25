import { devices, expect, test, type APIRequestContext } from '@playwright/test'

// Needs the worker and Mailpit: docker compose --profile app up -d --build, then
// E2E_BASE_URL=http://localhost:8290 npm run e2e
test.skip(!process.env.E2E_BASE_URL, 'needs the containerised stack')

const mail = 'http://localhost:8035/api/v1'
const png = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64')

async function emailTo(request: APIRequestContext, to: string, subject: string) {
  let id = ''
  await expect.poll(async () => {
    const found = await (await request.get(`${mail}/search`, { params: { query: `to:${to} subject:"${subject}"` } })).json()
    id = found.messages?.[0]?.ID ?? ''
    return id
  }, { timeout: 60_000, message: `email "${subject}" to ${to}` }).not.toBe('')
  return (await request.get(`${mail}/message/${id}`)).json()
}

test('sign up, import, publish, register on a phone, waitlist, check in, close and report', async ({ page, browser, request }) => {
  const id = Date.now().toString(36)
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))

  await page.goto('/signup')
  await page.getByLabel('Organisation name').fill(`Journey ${id}`)
  await page.getByLabel('Your name').fill('Sarah')
  await page.getByLabel('Email').fill(`sarah-${id}@example.test`)
  await page.getByLabel('Password').fill('correct-horse-battery')
  await page.getByRole('button', { name: 'Create account' }).click()

  // Onboarding: branding, then a 500-row file with untidy headers and repeats.
  await page.getByLabel('Logo').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png })
  await expect(page.getByRole('img', { name: 'Your logo' })).toBeVisible()
  await page.getByRole('button', { name: 'Save' }).click()
  const csv = ['E-Mail Address,First Name,SURNAME,Organisation,Course Name',
    ...Array.from({ length: 500 }, (_, i) => `person${i % 450}-${id}@example.test,Alex,Smith,Acme,Coaching`)].join('\n')
  await page.getByLabel('Excel (.xlsx) or CSV file').setInputFiles({ name: 'history.csv', mimeType: 'text/csv', buffer: Buffer.from(csv) })
  await page.getByRole('button', { name: 'Import', exact: true }).click()
  await expect(page.getByText('450 created · 50 merged · 0 skipped')).toBeVisible()
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByRole('button', { name: 'Create first event' }).click()

  // Wizard. The event is under way, so it can be checked in and closed straight away.
  const local = (ms: number) =>
    new Date(Date.now() + ms).toLocaleString('sv-SE', { timeZone: 'Europe/London' }).slice(0, 16).replace(' ', 'T')
  await page.getByLabel('Title').fill('First-Time Manager Essentials')
  await page.getByLabel('Starts (UK time)').fill(local(-3_600_000))
  await page.getByLabel('Ends (UK time)').fill(local(7_200_000))
  await page.getByLabel('Venue').fill('Leeds')
  await page.getByLabel('Capacity').fill('1')
  await page.getByLabel('Ticket price (£)').fill('199.99')
  await page.getByRole('button', { name: '2. Page' }).click()
  await page.getByLabel(/Hero image/).setInputFiles({ name: 'hero.png', mimeType: 'image/png', buffer: png })
  await expect(page.getByRole('button', { name: 'Remove image' })).toBeVisible()
  await page.getByRole('button', { name: '3. Form' }).click()
  await page.getByRole('button', { name: 'Add question' }).click()
  await page.getByLabel('Question', { exact: true }).fill('Interested in in-house training?')
  await page.getByLabel('Type').selectOption('checkbox')
  await page.getByRole('button', { name: 'Publish' }).click()
  const publicUrl = await page.getByRole('link', { name: /\/e\// }).getAttribute('href')
  const eventUrl = page.url()

  const phone = await browser.newContext({ ...devices['iPhone 13'], defaultBrowserType: undefined })
  const visitor = await phone.newPage()
  visitor.on('pageerror', (e) => errors.push(e.message))
  const register = async (email: string) => {
    await visitor.goto(publicUrl!)
    await visitor.getByRole('button', { name: 'Register' }).click()
    await visitor.screenshot({ path: 'test-results/shots/public.png', fullPage: true })
    await visitor.getByLabel('Email').fill(email)
    await visitor.getByLabel('First name').fill('Pat')
    await visitor.getByLabel('Last name').fill('Jones')
    await visitor.getByLabel('Interested in in-house training?').check()
    await visitor.getByLabel(/I agree/).check()
    await visitor.getByRole('button', { name: /^(Register|Join waitlist)$/ }).click()
  }
  const [first, second] = [`first-${id}@example.test`, `second-${id}@example.test`]
  await register(first)
  await expect(visitor.getByText('You are booked.')).toBeVisible()
  const confirmation = await emailTo(request, first, "You're booked")
  expect(confirmation.Attachments.map((a: { FileName: string }) => a.FileName)).toContain('event.ics')
  await register(second)
  await expect(visitor.getByText('You are on the waitlist.')).toBeVisible()

  // The event has started, so a cancellation makes no new offer; staff move the waitlisted person up.
  await visitor.goto(`/cancel/${/\/cancel\/([\w=-]+)/.exec(confirmation.HTML)![1]}`)
  await visitor.getByRole('button', { name: 'Cancel my booking' }).click()
  await expect(visitor.getByText('Your booking is cancelled.')).toBeVisible()

  await page.goto(eventUrl)
  await page.getByRole('tab', { name: 'Waitlist' }).click()
  await page.getByLabel(`Manage ${second}`).selectOption('status:registered')
  await page.getByRole('tab', { name: 'Attendees' }).click()
  const row = page.getByRole('row', { name: new RegExp(second) })
  await row.getByRole('button', { name: 'Attended' }).click()
  await expect(row.getByRole('cell', { name: 'Attended', exact: true })).toBeVisible()
  await row.getByLabel(`Paid: ${second}`).check()
  await expect(row.getByText('warm')).toBeVisible()

  const download = page.waitForEvent('download')
  await page.getByRole('link', { name: 'Export Excel' }).click()
  expect((await download).suggestedFilename()).toBe('attendees.xlsx')

  await page.getByRole('button', { name: 'Close Event' }).click()
  await page.getByLabel(`Value for ${second}`).fill('1500')
  await page.getByRole('button', { name: 'Create Deals' }).click()
  await emailTo(request, second, 'Thank you for coming')

  await page.getByRole('tab', { name: 'ROI' }).click()
  await page.getByLabel('Item (venue, trainer, catering)').fill('Venue')
  await page.getByLabel('Amount (£)').fill('100')
  await page.getByRole('button', { name: 'Add cost' }).click()
  await expect(page.getByText('£99.99')).toBeVisible()

  for (const [link, heading] of [['Pipeline', 'Pipeline'], ['Reports', 'Reports'], ['Dashboard', 'Dashboard'], ['Campaigns', 'Campaigns'], ['Settings', 'Settings'], ['Contacts', 'Contacts']]) {
    await page.getByRole('link', { name: link, exact: true }).click()
    await expect(page.getByRole('heading', { name: heading, exact: true })).toBeVisible()
    await page.screenshot({ path: `test-results/shots/${link}.png`, fullPage: true })
  }
  await visitor.goto(publicUrl!)
  await expect(visitor.getByText('Registration for this event is closed.')).toBeVisible()
  expect(errors).toEqual([])
  await phone.close()
})

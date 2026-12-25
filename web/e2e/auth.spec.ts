import { expect, test } from '@playwright/test'

test('sign up, log out and log back in', async ({ page }) => {
  const id = Date.now().toString(36)
  const email = `e2e-${id}@example.test`

  await page.goto('/signup')
  await page.getByLabel('Organisation name').fill(`Leeds Training ${id}`)
  await expect(page.getByLabel('Web address')).toHaveValue(`leeds-training-${id}`)
  await page.getByLabel('Your name').fill('Sarah')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill('correct-horse-battery')
  await page.getByRole('button', { name: 'Create account' }).click()

  await expect(page.getByRole('heading', { name: /Welcome/ })).toBeVisible()
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()
  await page.getByRole('link', { name: 'Contacts' }).click()
  await expect(page.getByRole('heading', { name: 'Contacts' })).toBeVisible()

  await page.getByRole('button', { name: 'Log out' }).click()
  await expect(page.getByRole('heading', { name: 'Log in' })).toBeVisible()

  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill('correct-horse-battery')
  await page.getByRole('button', { name: 'Log in' }).click()
  await expect(page.getByText(`Leeds Training ${id}`)).toBeVisible()
})

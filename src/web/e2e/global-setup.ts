import { chromium, type FullConfig } from '@playwright/test'
import { ALICE, authFile, BOB, searchBox } from './support.ts'

export default async function globalSetup(config: FullConfig): Promise<void> {
  const baseURL = config.projects[0].use.baseURL
  const browser = await chromium.launch()
  try {
    for (const user of [ALICE, BOB]) {
      const context = await browser.newContext({ baseURL })
      const page = await context.newPage()
      try {
        await page.goto('/login')
        await page.getByLabel('Email').fill(user.email)
        await page.getByLabel('Password').fill(user.password)
        await page.getByRole('button', { name: 'Sign in' }).click()
        await searchBox(page).waitFor({ timeout: 15_000 })
      } catch (error) {
        throw new Error(`Could not sign in as ${user.email} at ${baseURL}: is the Docker stack up?`, { cause: error })
      }
      await context.storageState({ path: authFile(user) })
      await context.close()
    }
  } finally {
    await browser.close()
  }
}

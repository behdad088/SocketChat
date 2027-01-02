import { expect, test, type Browser, type BrowserContext } from '@playwright/test'
import {
  ALICE,
  BOB,
  callPanel,
  dropHub,
  expectConnected,
  hangUpEverywhere,
  incomingCall,
  hubSocketCount,
  newCallEntry,
  openChatWith,
  openTab,
  selectedCandidateType,
  signIn,
  startCall,
  timerSeconds,
  type Session,
} from './support.ts'

let contexts: BrowserContext[] = []

async function aliceAndBob(browser: Browser, options: { forceRelay?: boolean } = {}): Promise<{ alice: Session; bob: Session }> {
  const alice = await signIn(browser, ALICE, options)
  contexts.push(alice.context)
  const bob = await signIn(browser, BOB, options)
  contexts.push(bob.context)
  await openChatWith(alice.page, BOB.email)
  await openChatWith(bob.page, ALICE.email)
  return { alice, bob }
}

test.afterEach(async () => {
  try {
    await hangUpEverywhere(contexts.flatMap((context) => context.pages()))
  } finally {
    for (const context of contexts) await context.close()
    contexts = []
  }
})

test('completes a call and records it on both sides', async ({ browser }) => {
  const { alice, bob } = await aliceAndBob(browser)

  const since = Date.now()
  await startCall(alice.page)
  await incomingCall(bob.page).getByRole('button', { name: 'Accept' }).click()

  await expectConnected(alice.page)
  await expectConnected(bob.page)
  await expect.poll(() => timerSeconds(alice.page)).toBeGreaterThanOrEqual(2)
  await callPanel(alice.page).getByRole('button', { name: 'End' }).click()

  await expect(await newCallEntry(alice.page, since)).toHaveText(/^📞 Voice call · 0:\d\d$/)
  await expect(await newCallEntry(bob.page, since)).toHaveText(/^📞 Voice call · 0:\d\d$/)
})

test('connects through the relay when it is forced', async ({ browser }) => {
  const { alice, bob } = await aliceAndBob(browser, { forceRelay: true })

  await startCall(bob.page)
  await incomingCall(alice.page).getByRole('button', { name: 'Accept' }).click()

  await expectConnected(bob.page)
  await expectConnected(alice.page)
  expect(await selectedCandidateType(bob.page)).toBe('relay')
  expect(await selectedCandidateType(alice.page)).toBe('relay')

  await callPanel(bob.page).getByRole('button', { name: 'End' }).click()
})

test('records a missed call when nobody answers', async ({ browser }) => {
  test.setTimeout(120_000)
  const { alice, bob } = await aliceAndBob(browser)

  const since = Date.now()
  await startCall(alice.page)
  await expect(incomingCall(bob.page)).toBeVisible()

  await expect(callPanel(alice.page).getByRole('status')).toHaveText('No answer', { timeout: 60_000 })
  await expect(incomingCall(bob.page)).toBeHidden()
  await expect(await newCallEntry(alice.page, since)).toHaveText('📞 No answer')
  await expect(await newCallEntry(bob.page, since)).toHaveText('📞 Missed voice call')
})

test('records a declined call', async ({ browser }) => {
  const { alice, bob } = await aliceAndBob(browser)

  const since = Date.now()
  await startCall(bob.page)
  await incomingCall(alice.page).getByRole('button', { name: 'Decline' }).click()

  await expect(callPanel(bob.page).getByRole('status')).toHaveText('Call declined')
  await expect(await newCallEntry(bob.page, since)).toHaveText('📞 Call declined')
  await expect(await newCallEntry(alice.page, since)).toHaveText('📞 Declined voice call')
})

test('answers in one tab and leaves the other tab quiet', async ({ browser }) => {
  const { alice, bob } = await aliceAndBob(browser)
  const bobSecondTab = await openTab(bob.context, new URL(bob.page.url()).pathname)
  await expect(bobSecondTab.getByRole('button', { name: 'Voice call' })).toBeEnabled()

  await startCall(alice.page)
  await expect(incomingCall(bob.page)).toBeVisible()
  await expect(incomingCall(bobSecondTab)).toBeVisible()
  await incomingCall(bob.page).getByRole('button', { name: 'Accept' }).click()

  await expect(incomingCall(bobSecondTab)).toBeHidden()
  await expect(callPanel(bobSecondTab)).toHaveCount(0)
  await expectConnected(bob.page)
  await expectConnected(alice.page)
  await expect(callPanel(bobSecondTab)).toHaveCount(0)

  await callPanel(alice.page).getByRole('button', { name: 'End' }).click()
})

test('keeps a connected call through a hub drop', async ({ browser }) => {
  const { alice, bob } = await aliceAndBob(browser)

  const since = Date.now()
  await startCall(bob.page)
  await incomingCall(alice.page).getByRole('button', { name: 'Accept' }).click()
  await expectConnected(bob.page)
  await expectConnected(alice.page)
  await expect.poll(() => timerSeconds(bob.page)).toBeGreaterThanOrEqual(2)
  const before = await timerSeconds(bob.page)

  await dropHub(bob.context)

  // Bob's client has reconnected through the route, and both timers run past where they were, so the call outlived
  // the rejoin without restarting.
  await expect.poll(() => hubSocketCount(bob.context)).toBeGreaterThan(0)
  await expect.poll(() => timerSeconds(bob.page)).toBeGreaterThan(before + 2)
  await expect.poll(() => timerSeconds(alice.page)).toBeGreaterThan(before + 2)

  await callPanel(bob.page).getByRole('button', { name: 'End' }).click()
  await expect(await newCallEntry(bob.page, since)).toHaveText(/^📞 Voice call · \d+:\d\d$/)
  await expect(await newCallEntry(alice.page, since)).toHaveText(/^📞 Voice call · \d+:\d\d$/)
})

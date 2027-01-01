import { expect, type Browser, type BrowserContext, type Locator, type Page, type WebSocketRoute } from '@playwright/test'

export interface TestUser {
  email: string
  password: string
}

export const ALICE: TestUser = { email: 'AliceSmith@email.com', password: 'Pass123$' }
export const BOB: TestUser = { email: 'BobSmith@email.com', password: 'Pass123$' }

export interface Session {
  context: BrowserContext
  page: Page
}

declare global {
  interface Window {
    __peerConnections?: RTCPeerConnection[]
  }
}

interface HubSocket {
  page: WebSocketRoute
  server: WebSocketRoute
}

// Identity allows 10 sign-ins a minute per address, so each user signs in once per run and later contexts reuse
// the tokens.
const signedIn = new Map<string, Awaited<ReturnType<BrowserContext['storageState']>>>()

const hubSockets = new WeakMap<BrowserContext, HubSocket[]>()

function recordPeerConnections() {
  const Native = window.RTCPeerConnection
  const recorded: RTCPeerConnection[] = []
  window.__peerConnections = recorded
  window.RTCPeerConnection = class extends Native {
    constructor(config?: RTCConfiguration) {
      super(config)
      recorded.push(this)
    }
  }
}

async function routeHub(context: BrowserContext) {
  const sockets: HubSocket[] = []
  hubSockets.set(context, sockets)
  await context.routeWebSocket(/\/hubs\/chat/, (ws) => {
    sockets.push({ page: ws, server: ws.connectToServer() })
  })
}

export async function forceRelay(context: BrowserContext): Promise<void> {
  await context.addInitScript(() => localStorage.setItem('socketchat.forceRelay', 'true'))
}

export async function signIn(browser: Browser, user: TestUser, options: { forceRelay?: boolean } = {}): Promise<Session> {
  const saved = signedIn.get(user.email)
  const context = await browser.newContext(saved ? { storageState: saved } : {})
  await context.addInitScript(recordPeerConnections)
  if (options.forceRelay) await forceRelay(context)
  await routeHub(context)

  const page = await context.newPage()
  if (saved) {
    await page.goto('/')
  } else {
    await page.goto('/login')
    await page.getByLabel('Email').fill(user.email)
    await page.getByLabel('Password').fill(user.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
  }
  await expect(searchBox(page)).toBeVisible()
  if (!saved) signedIn.set(user.email, await context.storageState())
  return { context, page }
}

function searchBox(page: Page): Locator {
  return page.getByLabel('Search chats or start one by email')
}

// Finding a user by email spends the daily lookup jar (50, refilling 1 every ~29 min), so each chat is looked up once
// per run and then opened by its address.
const chatIds = new Map<string, string>()

export async function openChatWith(page: Page, email: string): Promise<void> {
  const known = chatIds.get(email)
  if (known) {
    await page.goto(`/c/${known}`)
  } else {
    await searchBox(page).fill(email)
    await page.getByRole('button', { name: `Start chat with ${email}` }).click()
  }
  await expect(page).toHaveURL(/\/c\/[^/]+$/)
  chatIds.set(email, new URL(page.url()).pathname.split('/').pop()!)
}

export function callPanel(page: Page): Locator {
  return page.getByRole('region', { name: 'Voice call' })
}

export function incomingCall(page: Page): Locator {
  return page.getByRole('dialog', { name: 'Incoming voice call' })
}

// Earlier runs leave entries with the same text, so only an entry created after `since` (the host's clock, shared with
// the stack) counts.
export async function newCallEntry(page: Page, since: number): Promise<Locator> {
  const row = page.locator('li:has(.chat-call-entry)').last()
  await expect
    .poll(async () => {
      const createdAt = await row.locator('time').getAttribute('datetime', { timeout: 1_000 }).catch(() => null)
      return createdAt ? Date.parse(createdAt) : 0
    })
    .toBeGreaterThanOrEqual(since - 2_000)
  return row.locator('.chat-bubble-text')
}

export async function startCall(page: Page): Promise<void> {
  const button = page.getByRole('button', { name: 'Voice call' })
  await expect(button).toBeEnabled()
  await button.click()
  // A refused call (for example "Too many calls. Wait a moment.") fails here, with its message, not at Accept.
  await expect(callPanel(page).getByRole('status')).toHaveText(/^(Calling|Ringing)…$/)
}

export async function expectConnected(page: Page): Promise<void> {
  await expect(callPanel(page).getByRole('timer')).toHaveText(/^\d+:\d\d$/)
}

// -1 while no timer shows, for example while the call is reconnecting.
export async function timerSeconds(page: Page): Promise<number> {
  const text = await callPanel(page).getByRole('timer').textContent({ timeout: 1_000 }).catch(() => null)
  if (!text) return -1
  return text.split(':').reduce((total, part) => total * 60 + Number(part), 0)
}

export async function hangUpEverywhere(pages: Page[]): Promise<void> {
  for (const page of pages) {
    if (page.isClosed()) continue
    const end = callPanel(page).getByRole('button', { name: 'End' })
    if (!(await end.isVisible())) continue
    // The other side may end the call first, taking the button away mid-click.
    await end.click({ timeout: 2_000 }).catch(() => {})
    await expect(end).toBeHidden()
  }
}

interface StatsReport {
  type: string
  id: string
  selectedCandidatePairId?: string
  localCandidateId?: string
  nominated?: boolean
  state?: string
  candidateType?: string
}

export async function selectedCandidateType(page: Page): Promise<string | null> {
  return page.evaluate(async () => {
    const connections = window.__peerConnections ?? []
    const pc = connections[connections.length - 1]
    if (!pc) return null
    const reports: StatsReport[] = []
    ;(await pc.getStats()).forEach((report: StatsReport) => reports.push(report))
    const byId = new Map(reports.map((report) => [report.id, report]))
    const transport = reports.find((report) => report.type === 'transport' && report.selectedCandidatePairId)
    const pair = transport?.selectedCandidatePairId
      ? byId.get(transport.selectedCandidatePairId)
      : reports.find((report) => report.type === 'candidate-pair' && report.nominated && report.state === 'succeeded')
    const local = pair?.localCandidateId ? byId.get(pair.localCandidateId) : undefined
    return local?.candidateType ?? null
  })
}

export function hubSocketCount(context: BrowserContext): number {
  return hubSockets.get(context)?.length ?? 0
}

export async function openTab(context: BrowserContext, path: string): Promise<Page> {
  const page = await context.newPage()
  await page.goto(path)
  return page
}

// Closes both ends of every hub socket, as a network drop would; the client's automatic reconnect comes back
// through the same route. WebRTC media doesn't go through it.
export async function dropHub(context: BrowserContext): Promise<void> {
  const sockets = hubSockets.get(context) ?? []
  const open = sockets.splice(0, sockets.length)
  for (const socket of open) {
    await socket.server.close({ code: 4000, reason: 'test drop' })
    await socket.page.close({ code: 4000, reason: 'test drop' })
  }
}

import { endSessionInThisTab, getValidAccessToken } from '../../auth/api/authFetch.ts'
import { userIdFromToken } from '../../auth/api/tokenClaims.ts'
import type { ChatApi } from '../api/chatApi.ts'
import type { ChatHub, ChatHubEvents, createChatHub } from '../api/hubClient.ts'
import type { SyncCheckpoint } from '../api/types.ts'
import { createCallController, setCallController, type CallController } from '../call/callController.ts'
import { createCallNotifier } from '../call/callNotifications.ts'
import { setChatApi, setChatHub, useChatStore } from '../store/chatStore.ts'
import { checkpoints, unconfirmedSends } from '../store/reducers/sync.ts'
import { createPeerTyping } from '../typing/peerTyping.ts'

// Chat.API's POST /sync accepts at most this many conversations per request.
const SYNC_BATCH = 100
const MAX_RETRY_MS = 30_000

export interface ChatSession {
  hub: ChatHub
  calls: CallController
  stop(): Promise<void>
}

export interface ChatSessionDeps {
  api: ChatApi
  createHub: typeof createChatHub
  me: string
}

function chunk<T>(items: T[], size: number): T[][] {
  const chunks: T[][] = []
  for (let index = 0; index < items.length; index += size) chunks.push(items.slice(index, index + size))
  return chunks
}

export function startChatSession({ api, createHub, me }: ChatSessionDeps): ChatSession {
  setChatApi(api)
  const store = useChatStore.getState()
  store.startSession(me)
  // Failures surface in the list's Retry; settings load again on the next session.
  store.loadSettings().catch(() => {})
  // The list loads once the hub is connected, so no change falls between its snapshot and the first live event.
  // A first start that fails loads it early as well, and the first connect loads it again.
  const loadList = () => void useChatStore.getState().loadList('active', false).catch(() => {})

  // A reconnect must never run as whoever signed in on another tab since.
  const accessToken = async () => {
    const token = await getValidAccessToken()
    if (userIdFromToken(token) !== me) {
      endSessionInThisTab()
      throw new Error('The signed-in user changed')
    }
    return token
  }

  const loading = new Set<string>()
  const loadUnknownConversation = (conversationId: string) => {
    if (useChatStore.getState().channels[conversationId] || loading.has(conversationId)) return
    loading.add(conversationId)
    useChatStore
      .getState()
      .loadConversation(conversationId)
      .catch(() => {})
      .finally(() => loading.delete(conversationId))
  }

  const peerTyping = createPeerTyping((conversationId, typing) =>
    useChatStore.getState().setPeerTyping(conversationId, typing),
  )

  const handlers: ChatHubEvents = {
    messageReceived: (notification) => {
      if (notification.senderId !== me) peerTyping.stopped(notification.conversationId)
      useChatStore.getState().receiveMessage(notification)
      loadUnknownConversation(notification.conversationId)
    },
    messageUpdated: (notification) => useChatStore.getState().applyUpdate(notification),
    messageProcessed: (notification) => useChatStore.getState().applyProcessed(notification),
    channelUpdated: (change) => useChatStore.getState().applyChannelState(change),
    presenceChanged: (presence) => {
      useChatStore.getState().applyPresence(presence)
      if (presence.isOnline) return
      for (const channel of Object.values(useChatStore.getState().channels)) {
        if (channel.peer.userId === presence.userId) peerTyping.stopped(channel.conversationId)
      }
    },
    readReceipt: (notification) => useChatStore.getState().applyReadReceipt(notification),
    settingsUpdated: (notification) => useChatStore.getState().applySettings(notification),
    typingChanged: ({ conversationId, isTyping }) =>
      isTyping ? peerTyping.started(conversationId) : peerTyping.stopped(conversationId),
    incomingCall: (notification) => {
      calls.incomingCall(notification)
      loadUnknownConversation(notification.conversationId)
    },
    callAccepted: (notification) => calls.callAccepted(notification),
    callSignal: (notification) => calls.callSignal(notification),
    callUpdated: (notification) => calls.callUpdated(notification),
    callEnded: (notification) => calls.callEnded(notification),
    connectionChanged: (state) => {
      useChatStore.getState().setConnection(state)
      if (state !== 'connected') peerTyping.clearAll()
      // SignalR's automatic reconnect has given up, or the server closed the connection.
      if (state === 'disconnected' && !starting) scheduleStart()
    },
    reconnected: () => {
      calls.reconnected()
      void catchUp(checkpoints(useChatStore.getState()))
    },
  }
  // SignalR can still deliver an event after stop(); by then the store may belong to the next user.
  const guarded =
    <A extends unknown[]>(handler: (...args: A) => void) =>
    (...args: A) => {
      if (!stopped) handler(...args)
    }
  const events: ChatHubEvents = {
    messageReceived: guarded(handlers.messageReceived),
    messageUpdated: guarded(handlers.messageUpdated),
    messageProcessed: guarded(handlers.messageProcessed),
    channelUpdated: guarded(handlers.channelUpdated),
    presenceChanged: guarded(handlers.presenceChanged),
    readReceipt: guarded(handlers.readReceipt),
    settingsUpdated: guarded(handlers.settingsUpdated),
    typingChanged: guarded(handlers.typingChanged),
    incomingCall: guarded(handlers.incomingCall),
    callAccepted: guarded(handlers.callAccepted),
    callSignal: guarded(handlers.callSignal),
    callUpdated: guarded(handlers.callUpdated),
    callEnded: guarded(handlers.callEnded),
    connectionChanged: guarded(handlers.connectionChanged),
    reconnected: guarded(handlers.reconnected),
  }

  // Sends are resent first: sync's pending messages carry no correlation id, so a send the hub already took
  // would otherwise come back as a second copy beside the one marked "Not sent".
  // The checkpoints are taken when the connection comes back: live messages saved during the resend would
  // otherwise move them past everything missed while offline.
  const runCatchUp = async (snapshot: SyncCheckpoint[]) => {
    await accessToken()
    const store = useChatStore.getState()
    store.expireSends(Date.now())
    await Promise.allSettled(unconfirmedSends(store, Date.now()).map((entry) => store.retry(entry.correlationId)))
    if (stopped) return

    const reload: string[] = []
    for (const batch of chunk(snapshot, SYNC_BATCH)) {
      const response = await api.sync(batch)
      if (stopped) return
      reload.push(...useChatStore.getState().applySync(response))
    }
    await Promise.allSettled([
      ...reload.map((conversationId) => useChatStore.getState().loadHistory(conversationId, false)),
      useChatStore.getState().loadList('active', false),
      ...(useChatStore.getState().lists.archived.loaded ? [useChatStore.getState().loadList('archived', false)] : []),
    ])
  }

  let catchingUp: Promise<void> | null = null
  let queued: SyncCheckpoint[] | null = null
  const catchUp = async (snapshot: SyncCheckpoint[]): Promise<void> => {
    if (catchingUp) {
      // A queued snapshot is older, so it wins for every conversation it already covers.
      const covered = new Set(queued?.map((checkpoint) => checkpoint.conversation_id))
      queued = [...(queued ?? []), ...snapshot.filter((checkpoint) => !covered.has(checkpoint.conversation_id))]
      return catchingUp
    }
    catchingUp = (async () => {
      let next: SyncCheckpoint[] | null = snapshot
      while (next && !stopped) {
        await runCatchUp(next).catch(() => {})
        next = queued
        queued = null
      }
    })()
    try {
      await catchingUp
    } finally {
      catchingUp = null
    }
  }

  const hub = createHub(events, accessToken)
  setChatHub(hub)
  const calls = createCallController({ hub, api, notifier: createCallNotifier() })
  setCallController(calls)
  const exitCall = () => calls.exit()
  let stopped = false
  let starting = false
  let everConnected = false
  let failedStarts = 0
  let retryTimer: number | undefined

  // Only from 'disconnected': SignalR refuses start() while its own reconnect is running.
  const connect = async (initial = false) => {
    window.clearTimeout(retryTimer)
    if (stopped || starting || (!initial && useChatStore.getState().connection !== 'disconnected')) return
    starting = true
    try {
      await hub.start()
    } catch {
      starting = false
      if (stopped) return
      if (initial) loadList()
      useChatStore.getState().setConnection('disconnected')
      scheduleStart()
      return
    }
    starting = false
    failedStarts = 0
    const { messages, outbox } = useChatStore.getState()
    const first = !everConnected
    everConnected = true
    if (first) loadList()
    else calls.reconnected()
    if (!first || Object.keys(messages).length > 0 || Object.keys(outbox).length > 0) {
      void catchUp(checkpoints(useChatStore.getState()))
    }
  }

  function scheduleStart() {
    if (stopped) return
    window.clearTimeout(retryTimer)
    retryTimer = window.setTimeout(() => void connect(), Math.min(MAX_RETRY_MS, 1000 * 2 ** failedStarts++))
  }

  const connectNow = () => {
    if (document.visibilityState !== 'hidden') void connect()
  }
  window.addEventListener('online', connectNow)
  window.addEventListener('pagehide', exitCall)
  document.addEventListener('visibilitychange', connectNow)
  void connect(true)

  return {
    hub,
    calls,
    async stop() {
      stopped = true
      window.clearTimeout(retryTimer)
      peerTyping.dispose()
      calls.dispose()
      setCallController(null)
      window.removeEventListener('online', connectNow)
      window.removeEventListener('pagehide', exitCall)
      document.removeEventListener('visibilitychange', connectNow)
      setChatHub(null)
      await hub.stop()
    },
  }
}

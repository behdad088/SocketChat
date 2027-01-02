import { create } from 'zustand'
import { ChatApiError, chatApi, type ChatApi } from '../api/chatApi.ts'
import { hubErrorCode, type ChatHub } from '../api/hubClient.ts'
import type {
  ChannelStateDto,
  ChannelUpdatedNotification,
  ChatMessageNotification,
  MessageProcessedNotification,
  PresenceNotification,
  ReadReceiptNotification,
  SettingsNotification,
  SyncResponse,
} from '../api/types.ts'
import {
  emptyChatData,
  type ChannelState,
  type ChatData,
  type ConnectionState,
  type Message,
  type OutboxEntry,
} from '../model.ts'
import {
  channelLoaded,
  channelsLoaded,
  channelStateChanged,
  listLoadFailed,
  presenceChanged,
  type ChatListName,
} from './reducers/channels.ts'
import {
  connectionChanged,
  openConversationChanged,
  sessionStarted,
  settingsLoaded,
} from './reducers/session.ts'
import {
  historyLoaded,
  localId,
  messageProcessed,
  messageReceived,
  messageUpdated,
  readReceipt,
  toMessage,
} from './reducers/messages.ts'
import { retryStarted, sendAccepted, sendFailed, sendStarted } from './reducers/outbox.ts'
import { quotedLoaded } from './reducers/quotes.ts'
import { expireOldSends, settingsUpdated, synced } from './reducers/sync.ts'
import { peerTypingChanged, peerTypingCleared } from './reducers/typing.ts'
import { selectReadTarget } from './selectors.ts'
import { compareIds } from '../ulid.ts'

export interface PreferencesChange {
  state?: ChannelState
  isPinned?: boolean
}

export type FindResult = 'found' | 'missing' | 'failed' | 'cancelled'

export type StartChatResult =
  | { outcome: 'started'; conversationId: string }
  | { outcome: 'not_found' }
  | { outcome: 'self' }
  | { outcome: 'too_many_lookups' }
  | { outcome: 'too_many_chats' }
  | { outcome: 'cancelled' }

export interface ChatActions {
  startSession(me: string): void
  setConnection(state: ConnectionState): void
  setOpenConversation(conversationId: string | null): void
  setReadReceipts(enabled: boolean): void
  applyChannelState(change: ChannelStateDto | ChannelUpdatedNotification): void
  applyPresence(presence: PresenceNotification): void
  receiveMessage(notification: ChatMessageNotification): void
  applyProcessed(notification: MessageProcessedNotification): void
  applyReadReceipt(notification: ReadReceiptNotification): void
  applyUpdate(notification: ChatMessageNotification): void
  applySettings(notification: SettingsNotification): void
  setPeerTyping(conversationId: string, typing: boolean): void
  clearPeerTyping(): void
  sendTyping(conversationId: string, isTyping: boolean): void
  applySync(response: SyncResponse): string[]
  expireSends(now: number): void
  updateReadReceipts(enabled: boolean): Promise<void>
  loadHistory(conversationId: string, older: boolean, limit?: number): Promise<void>
  findMessage(conversationId: string, messageId: string, signal: AbortSignal): Promise<FindResult>
  loadQuoted(messageId: string): Promise<void>
  send(conversationId: string, content: string, repliedTo?: string | null): Promise<void>
  retry(correlationId: string): Promise<void>
  markRead(conversationId: string): Promise<void>
  edit(message: Message, content: string): Promise<void>
  remove(message: Message): Promise<void>
  react(message: Message, emoji: string): Promise<void>
  loadSettings(): Promise<void>
  loadList(list: ChatListName, more: boolean): Promise<void>
  loadConversation(conversationId: string): Promise<boolean>
  setPreferences(conversationId: string, change: PreferencesChange): Promise<void>
  startChatByEmail(email: string): Promise<StartChatResult>
  reset(): void
}

export type ChatStore = ChatData & ChatActions

let api: ChatApi = chatApi
let hub: ChatHub | null = null

// The session passes its API here; tests pass a stub.
export function setChatApi(next: ChatApi): void {
  api = next
}

export function setChatHub(next: ChatHub | null): void {
  hub = next
}

// The change itself arrives as MessageUpdated, on this device too.
function connectedHub(): ChatHub {
  if (!hub) throw new Error('Invocation canceled due to the underlying connection being closed.')
  return hub
}

const TOO_MANY = Symbol('too many requests')

async function refusedAs429<T>(call: () => Promise<T>): Promise<T | typeof TOO_MANY> {
  try {
    return await call()
  } catch (error) {
    if (error instanceof ChatApiError && error.status === 429) return TOO_MANY
    throw error
  }
}

// Each start and reset begins a new session. Requests are keyed by it, so one still in flight at sign-out holds back
// nothing in the next session, even when the same user signs in again.
let session = 0
const listsInFlight = new Set<string>()
const historyInFlight = new Map<string, Promise<void>>()
const readInFlight = new Map<string, string>()
const quotesInFlight = new Set<string>()
const inFlightKey = (started: number, key: string) => `${started}:${key}`
const FIND_PAGE_SIZE = 100

// Every action is a pure reducer from ./reducers applied to the current data. Async actions drop their result
// when the session changed while they waited.
export const useChatStore = create<ChatStore>()((set, get) => {
  const apply = <A extends unknown[]>(reducer: (state: ChatData, ...args: A) => ChatData) =>
    (...args: A) => set((store) => reducer(store, ...args))

  const sameSession = (started: number) => started === session && get().me !== null

  const invokeSend = async (entry: OutboxEntry) => {
    const started = session
    try {
      const result = await connectedHub().sendMessage({
        conversationId: entry.conversationId,
        content: entry.content,
        repliedTo: entry.repliedTo,
        correlationId: entry.correlationId,
      })
      if (sameSession(started)) set((store) => sendAccepted(store, entry.correlationId, result))
    } catch (error) {
      if (sameSession(started)) set((store) => sendFailed(store, entry.correlationId, hubErrorCode(error)))
    }
  }

  return {
    ...emptyChatData,
    startSession(me) {
      session += 1
      set((store) => sessionStarted(store, me))
    },
    setConnection: apply(connectionChanged),
    setOpenConversation: apply(openConversationChanged),
    setReadReceipts: apply(settingsLoaded),
    applyChannelState: apply(channelStateChanged),
    applyPresence: apply(presenceChanged),
    receiveMessage: apply(messageReceived),
    applyProcessed: apply(messageProcessed),
    applyReadReceipt: apply(readReceipt),
    applyUpdate: apply(messageUpdated),
    applySettings: apply(settingsUpdated),
    expireSends: apply(expireOldSends),
    setPeerTyping: apply(peerTypingChanged),
    clearPeerTyping: apply(peerTypingCleared),

    sendTyping(conversationId, isTyping) {
      if (!hub || get().connection !== 'connected') return
      hub.typing({ conversationId, isTyping }).catch(() => {})
    },

    applySync(response) {
      const { state, reload } = synced(get(), response)
      set(state)
      return reload
    },

    async updateReadReceipts(enabled) {
      const started = session
      const settings = await api.updateSettings(enabled)
      if (sameSession(started)) set((store) => settingsLoaded(store, settings.read_receipts))
    },

    async loadSettings() {
      const started = session
      const settings = await api.getSettings()
      if (sameSession(started)) set((store) => settingsLoaded(store, settings.read_receipts))
    },

    async loadList(list, more) {
      const started = session
      const cursor = more ? get().lists[list].nextCursor : null
      const key = inFlightKey(started, list)
      if ((more && !cursor) || listsInFlight.has(key)) return

      listsInFlight.add(key)
      try {
        const page = await api.listChannels(list === 'archived', cursor)
        if (sameSession(started)) set((store) => channelsLoaded(store, list, page, !more))
      } catch (error) {
        if (sameSession(started)) set((store) => listLoadFailed(store, list))
        throw error
      } finally {
        listsInFlight.delete(key)
      }
    },

    async loadQuoted(messageId) {
      const started = session
      const key = inFlightKey(started, messageId)
      const { quoted, messages } = get()
      const loaded = Object.values(messages).some((conversation) => conversation.byId[messageId])
      if (loaded || quoted[messageId] !== undefined || quotesInFlight.has(key)) return

      quotesInFlight.add(key)
      try {
        const dto = await api.getMessage(messageId)
        if (sameSession(started)) set((store) => quotedLoaded(store, messageId, dto ? toMessage(dto, 'saved') : 'missing'))
      } catch {
        if (sameSession(started)) set((store) => quotedLoaded(store, messageId, 'failed'))
      } finally {
        quotesInFlight.delete(key)
      }
    },

    async loadConversation(conversationId) {
      const started = session
      const dto = await api.getConversation(conversationId)
      if (!dto || !sameSession(started)) return false
      set((store) => channelLoaded(store, dto))
      return true
    },

    loadHistory(conversationId, older, limit) {
      const started = session
      const before = older ? (get().messages[conversationId]?.nextBefore ?? null) : null
      const key = inFlightKey(started, conversationId)
      const pending = historyInFlight.get(key)
      if (pending) return pending
      if (older && !before) return Promise.resolve()

      const load = (async () => {
        try {
          const page = await api.getMessages(conversationId, before, limit)
          if (sameSession(started)) set((store) => historyLoaded(store, conversationId, page, !older))
        } finally {
          historyInFlight.delete(key)
        }
      })()
      historyInFlight.set(key, load)
      return load
    },

    async findMessage(conversationId, messageId, signal) {
      const started = session
      const quoted = get().quoted[messageId]
      if (quoted === 'missing' || (typeof quoted === 'object' && quoted.conversationId !== conversationId)) {
        return 'missing'
      }
      if (!get().messages[conversationId]?.loaded) {
        try {
          await get().loadHistory(conversationId, false)
        } catch {
          return 'failed'
        }
        if (signal.aborted || !sameSession(started)) return 'cancelled'
      }
      for (;;) {
        const conversation = get().messages[conversationId]
        if (conversation?.byId[messageId]) return 'found'
        // Sync can hold messages older than the paged run, so only the cursor marks where loaded history ends.
        const before = conversation?.nextBefore
        if (!before || compareIds(messageId, before) > 0) return 'missing'
        try {
          await get().loadHistory(conversationId, true, FIND_PAGE_SIZE)
        } catch {
          return 'failed'
        }
        if (signal.aborted || !sameSession(started)) return 'cancelled'
      }
    },

    async send(conversationId, content, repliedTo = null) {
      const correlationId = crypto.randomUUID()
      const startedAt = Date.now()
      const entry: OutboxEntry = {
        correlationId,
        conversationId,
        content,
        tempId: localId(startedAt, correlationId),
        messageId: null,
        startedAt,
        repliedTo,
      }
      set((store) => sendStarted(store, entry))
      await invokeSend(entry)
    },

    async retry(correlationId) {
      const entry = get().outbox[correlationId]
      if (!entry) return
      set((store) => retryStarted(store, correlationId))
      await invokeSend(entry)
    },

    async markRead(conversationId) {
      const started = session
      const target = selectReadTarget(get(), conversationId)
      const channel = get().channels[conversationId]
      const key = inFlightKey(started, conversationId)
      if (!target || !channel || readInFlight.get(key) === target) return

      readInFlight.set(key, target)
      try {
        const updated = await api.markRead(channel.peer.userId, target)
        if (sameSession(started)) set((store) => channelStateChanged(store, updated))
      } finally {
        if (readInFlight.get(key) === target) readInFlight.delete(key)
      }
    },

    edit: (message, content) =>
      connectedHub().editMessage({ conversationId: message.conversationId, messageId: message.id, content }),

    remove: (message) =>
      connectedHub().deleteMessage({ conversationId: message.conversationId, messageId: message.id }),

    react(message, emoji) {
      const ids = { conversationId: message.conversationId, messageId: message.id }
      const current = message.reactions.find((reaction) => reaction.userId === get().me)?.emoji
      return current === emoji ? connectedHub().removeReaction(ids) : connectedHub().setReaction({ ...ids, emoji })
    },

    async setPreferences(conversationId, change) {
      const channel = get().channels[conversationId]
      if (!channel) return
      const started = session
      const updated = await api.setChannelPreferences(channel.peer.userId, {
        state: change.state,
        is_pinned: change.isPinned,
      })
      if (sameSession(started)) set((store) => channelStateChanged(store, updated))
    },

    async startChatByEmail(email) {
      const started = session
      const user = await refusedAs429(() => api.findUserByEmail(email.trim()))
      if (!sameSession(started)) return { outcome: 'cancelled' }
      if (user === TOO_MANY) return { outcome: 'too_many_lookups' }
      if (!user) return { outcome: 'not_found' }
      if (user.user_id === get().me) return { outcome: 'self' }

      const conversationId = await refusedAs429(() => api.startConversation(user.user_id))
      if (!sameSession(started)) return { outcome: 'cancelled' }
      if (conversationId === TOO_MANY) return { outcome: 'too_many_chats' }
      await get().loadConversation(conversationId)
      if (!sameSession(started)) return { outcome: 'cancelled' }
      return { outcome: 'started', conversationId }
    },

    reset() {
      session += 1
      set(emptyChatData)
    },
  }
})

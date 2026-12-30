import { create } from 'zustand'
import { chatApi, type ChatApi } from '../api/chatApi.ts'
import type { ChannelUpdatedNotification, ChannelStateDto, PresenceNotification } from '../api/types.ts'
import { emptyChatData, type ChannelState, type ChatData, type ConnectionState } from '../model.ts'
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

export interface PreferencesChange {
  state?: ChannelState
  isPinned?: boolean
}

export type StartChatResult =
  | { outcome: 'started'; conversationId: string }
  | { outcome: 'not_found' }
  | { outcome: 'self' }

export interface ChatActions {
  startSession(me: string): void
  setConnection(state: ConnectionState): void
  setOpenConversation(conversationId: string | null): void
  setReadReceipts(enabled: boolean): void
  applyChannelState(change: ChannelStateDto | ChannelUpdatedNotification): void
  applyPresence(presence: PresenceNotification): void
  loadSettings(): Promise<void>
  loadList(list: ChatListName, more: boolean): Promise<void>
  loadConversation(conversationId: string): Promise<boolean>
  setPreferences(conversationId: string, change: PreferencesChange): Promise<void>
  startChatByEmail(email: string): Promise<StartChatResult>
  reset(): void
}

export type ChatStore = ChatData & ChatActions

let api: ChatApi = chatApi

// The session passes its API here; tests pass a stub.
export function setChatApi(next: ChatApi): void {
  api = next
}

const listsInFlight = new Set<ChatListName>()

// Every action is a pure reducer from ./reducers applied to the current data. Async actions drop their result
// when the session changed while they waited.
export const useChatStore = create<ChatStore>()((set, get) => {
  const apply = <A extends unknown[]>(reducer: (state: ChatData, ...args: A) => ChatData) =>
    (...args: A) => set((store) => reducer(store, ...args))

  const sameSession = (me: string | null) => me !== null && get().me === me

  return {
    ...emptyChatData,
    startSession: apply(sessionStarted),
    setConnection: apply(connectionChanged),
    setOpenConversation: apply(openConversationChanged),
    setReadReceipts: apply(settingsLoaded),
    applyChannelState: apply(channelStateChanged),
    applyPresence: apply(presenceChanged),

    async loadSettings() {
      const me = get().me
      const settings = await api.getSettings()
      if (sameSession(me)) set((store) => settingsLoaded(store, settings.read_receipts))
    },

    async loadList(list, more) {
      const { me, lists } = get()
      const cursor = more ? lists[list].nextCursor : null
      if ((more && !cursor) || listsInFlight.has(list)) return

      listsInFlight.add(list)
      try {
        const page = await api.listChannels(list === 'archived', cursor)
        if (sameSession(me)) set((store) => channelsLoaded(store, list, page, !more))
      } catch (error) {
        if (sameSession(me)) set((store) => listLoadFailed(store, list))
        throw error
      } finally {
        listsInFlight.delete(list)
      }
    },

    async loadConversation(conversationId) {
      const me = get().me
      const dto = await api.getConversation(conversationId)
      if (!dto || !sameSession(me)) return false
      set((store) => channelLoaded(store, dto))
      return true
    },

    async setPreferences(conversationId, change) {
      const channel = get().channels[conversationId]
      if (!channel) return
      const me = get().me
      const updated = await api.setChannelPreferences(channel.peer.userId, {
        state: change.state,
        is_pinned: change.isPinned,
      })
      if (sameSession(me)) set((store) => channelStateChanged(store, updated))
    },

    async startChatByEmail(email) {
      const user = await api.findUserByEmail(email.trim())
      if (!user) return { outcome: 'not_found' }
      if (user.user_id === get().me) return { outcome: 'self' }

      const conversationId = await api.startConversation(user.user_id)
      await get().loadConversation(conversationId)
      return { outcome: 'started', conversationId }
    },

    reset: () => set(emptyChatData),
  }
})

import { endSessionInThisTab, getValidAccessToken } from '../../auth/api/authFetch.ts'
import { userIdFromToken } from '../../auth/api/tokenClaims.ts'
import type { ChatApi } from '../api/chatApi.ts'
import type { ChatHub, ChatHubEvents, createChatHub } from '../api/hubClient.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'

export interface ChatSession {
  hub: ChatHub
  stop(): Promise<void>
}

export interface ChatSessionDeps {
  api: ChatApi
  createHub: typeof createChatHub
  me: string
}

export function startChatSession({ api, createHub, me }: ChatSessionDeps): ChatSession {
  setChatApi(api)
  const store = useChatStore.getState()
  store.startSession(me)
  // Failures surface in the list's Retry; settings load again on the next session.
  store.loadSettings().catch(() => {})
  store.loadList('active', false).catch(() => {})

  // A reconnect must never run as whoever signed in on another tab since.
  const accessToken = async () => {
    const token = await getValidAccessToken()
    if (userIdFromToken(token) !== me) {
      endSessionInThisTab()
      throw new Error('The signed-in user changed')
    }
    return token
  }

  const events: ChatHubEvents = {
    messageReceived: () => {},
    messageUpdated: () => {},
    messageProcessed: () => {},
    channelUpdated: (change) => useChatStore.getState().applyChannelState(change),
    presenceChanged: (presence) => useChatStore.getState().applyPresence(presence),
    readReceipt: () => {},
    settingsUpdated: () => {},
    connectionChanged: (state) => useChatStore.getState().setConnection(state),
    reconnected: () => {},
  }

  const hub = createHub(events, accessToken)
  let stopped = false
  hub.start().catch(() => {
    if (!stopped) useChatStore.getState().setConnection('disconnected')
  })

  return {
    hub,
    async stop() {
      stopped = true
      await hub.stop()
    },
  }
}

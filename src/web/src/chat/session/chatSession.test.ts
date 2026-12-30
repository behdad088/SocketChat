import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chatApi, type ChatApi } from '../api/chatApi.ts'
import type { ChatHub, ChatHubEvents } from '../api/hubClient.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'
import { channelDto, received } from '../../test/chatFixtures.ts'
import { startChatSession, type ChatSession } from './chatSession.ts'

interface FakeHub extends ChatHub {
  emit<K extends keyof ChatHubEvents>(event: K, ...args: Parameters<ChatHubEvents[K]>): void
}

function fakeHub(): { createHub: (events: ChatHubEvents) => FakeHub; hub: () => FakeHub } {
  let created: FakeHub | null = null
  return {
    createHub(events) {
      created = {
        start: vi.fn().mockResolvedValue(undefined),
        stop: vi.fn().mockResolvedValue(undefined),
        sendMessage: vi.fn(),
        editMessage: vi.fn(),
        deleteMessage: vi.fn(),
        setReaction: vi.fn(),
        removeReaction: vi.fn(),
        emit: (event, ...args) => (events[event] as (...values: typeof args) => void)(...args),
      }
      return created
    },
    hub: () => created!,
  }
}

function fakeApi(overrides: Partial<ChatApi> = {}): ChatApi {
  return {
    ...chatApi,
    getSettings: vi.fn().mockResolvedValue({ read_receipts: true }),
    listChannels: vi.fn().mockResolvedValue({ items: [], next_cursor: null }),
    getConversation: vi.fn().mockResolvedValue(channelDto({ conversation_id: 'C9' })),
    ...overrides,
  }
}

describe('startChatSession', () => {
  let session: ChatSession | null = null

  beforeEach(() => useChatStore.getState().reset())

  afterEach(async () => {
    await session?.stop()
    session = null
    setChatApi(chatApi)
  })

  it('loads a conversation it does not know once when messages arrive for it', async () => {
    const api = fakeApi()
    const hubs = fakeHub()
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })

    hubs.hub().emit('messageReceived', received(1, { conversationId: 'C9' }))
    hubs.hub().emit('messageReceived', received(2, { conversationId: 'C9' }))

    await vi.waitFor(() => expect(useChatStore.getState().channels.C9).toBeDefined())
    expect(api.getConversation).toHaveBeenCalledTimes(1)
    expect(api.getConversation).toHaveBeenCalledWith('C9')
  })
})

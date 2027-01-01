import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chatApi, type ChatApi } from '../api/chatApi.ts'
import type { ChatHub, ChatHubEvents } from '../api/hubClient.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { historyLoaded } from '../store/reducers/messages.ts'
import { callHubMethods, channelDto, messageDto, messageId, received } from '../../test/chatFixtures.ts'
import { onSessionExpired } from '../../auth/api/authFetch.ts'
import { saveTokens } from '../../auth/api/tokenStore.ts'
import { fakeJwt } from '../../test/jwt.ts'
import type { ActiveCall } from '../model.ts'
import { callController } from '../call/callController.ts'
import { startChatSession, type ChatSession } from './chatSession.ts'

function signInAs(sub: string) {
  saveTokens({ accessToken: fakeJwt({ sub }), refreshToken: 'refresh', expiresAt: Date.now() + 3_600_000 })
}

interface FakeHub extends ChatHub {
  emit<K extends keyof ChatHubEvents>(event: K, ...args: Parameters<ChatHubEvents[K]>): void
}

function fakeHub(options: { failFirstStart?: boolean } = {}): {
  createHub: (events: ChatHubEvents) => FakeHub
  hub: () => FakeHub
} {
  let created: FakeHub | null = null
  return {
    createHub(events) {
      created = {
        ...callHubMethods(),
        start: options.failFirstStart
          ? vi.fn().mockRejectedValueOnce(new Error('Failed to start')).mockResolvedValue(undefined)
          : vi.fn().mockResolvedValue(undefined),
        stop: vi.fn().mockResolvedValue(undefined),
        sendMessage: vi.fn(),
        editMessage: vi.fn(),
        deleteMessage: vi.fn(),
        setReaction: vi.fn(),
        removeReaction: vi.fn(),
        typing: vi.fn().mockResolvedValue(undefined),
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
    getMessages: vi.fn().mockResolvedValue({ messages: [], next_before: null }),
    sync: vi.fn().mockImplementation((checkpoints: { conversation_id: string }[]) =>
      Promise.resolve({
        conversations: checkpoints.map((checkpoint) => ({
          conversation_id: checkpoint.conversation_id,
          status: 'ok',
          new_messages: [],
          changed_messages: [],
          pending_messages: [],
          is_complete: true,
        })),
      }),
    ),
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

  it('the list loads after the first connect', async () => {
    const api = fakeApi()
    const hubs = fakeHub()
    let connected!: () => void
    session = startChatSession({
      api,
      createHub: (events) => {
        const hub = hubs.createHub(events)
        hub.start = vi.fn(() => new Promise<void>((resolve) => (connected = resolve)))
        return hub
      },
      me: 'me',
    })
    await Promise.resolve()
    expect(api.listChannels).not.toHaveBeenCalled()

    connected()

    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(1))
  })

  it('loads the list without waiting when the first connect fails', async () => {
    const api = fakeApi()
    const hubs = fakeHub({ failFirstStart: true })

    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })

    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(1))
  })

  it('loads the list again once a connect succeeds after the first failed', async () => {
    const api = fakeApi()
    const hubs = fakeHub({ failFirstStart: true })
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(1))
    await vi.waitFor(() => expect(useChatStore.getState().connection).toBe('disconnected'))

    window.dispatchEvent(new Event('online'))

    await vi.waitFor(() => expect(hubs.hub().start).toHaveBeenCalledTimes(2))
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(2))
  })

  it('handlers do nothing after stop', async () => {
    const hubs = fakeHub()
    const stopped = startChatSession({ api: fakeApi(), createHub: hubs.createHub, me: 'me' })
    await stopped.stop()

    hubs.hub().emit('messageReceived', received(1))

    expect(useChatStore.getState().messages.C1).toBeUndefined()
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

function loadConversations(count: number) {
  let state = { ...useChatStore.getState() }
  for (let index = 1; index <= count; index++) {
    const conversationId = `C${index}`
    state = { ...state, ...channelLoaded(state, channelDto({ conversation_id: conversationId })) }
    state = {
      ...state,
      ...historyLoaded(state, conversationId, { messages: [messageDto(index, { conversation_id: conversationId })], next_before: null }, true),
    }
  }
  useChatStore.setState(state)
}

describe('peer typing', () => {
  let session: ChatSession | null = null

  beforeEach(() => {
    vi.useFakeTimers()
    useChatStore.getState().reset()
  })

  afterEach(async () => {
    await session?.stop()
    session = null
    setChatApi(chatApi)
    vi.useRealTimers()
  })

  const start = () => {
    const hubs = fakeHub()
    session = startChatSession({ api: fakeApi(), createHub: hubs.createHub, me: 'me' })
    useChatStore.setState((state) => channelLoaded(state, channelDto({ conversation_id: 'C1' })))
    return hubs.hub()
  }
  const typingStarted = { conversationId: 'C1', userId: 'peer-C1', isTyping: true }

  it('shows the peer typing on a typing event', () => {
    const hub = start()

    hub.emit('typingChanged', typingStarted)

    expect(useChatStore.getState().peerTyping).toEqual({ C1: true })
  })

  it('clears typing on a stopped event', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    hub.emit('typingChanged', { ...typingStarted, isTyping: false })

    expect(useChatStore.getState().peerTyping).toEqual({})
  })

  it('clears typing when that peer’s message arrives', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    hub.emit('messageReceived', received(1, { conversationId: 'C1', senderId: 'peer-C1' }))

    expect(useChatStore.getState().peerTyping).toEqual({})
  })

  it('keeps typing when my own message arrives', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    hub.emit('messageReceived', received(1, { conversationId: 'C1', senderId: 'me' }))

    expect(useChatStore.getState().peerTyping).toEqual({ C1: true })
  })

  it('clears typing when the peer goes offline', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    hub.emit('presenceChanged', { userId: 'peer-C1', isOnline: false, lastOnline: '2027-01-01T00:00:00Z' })

    expect(useChatStore.getState().peerTyping).toEqual({})
  })

  it('clears all typing when the connection drops', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    hub.emit('connectionChanged', 'reconnecting')

    expect(useChatStore.getState().peerTyping).toEqual({})
  })

  it('expires typing after 8 s without another event', () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)

    vi.advanceTimersByTime(8_000)

    expect(useChatStore.getState().peerTyping).toEqual({})
  })

  it('stop cancels pending typing expiries', async () => {
    const hub = start()
    hub.emit('typingChanged', typingStarted)
    await session!.stop()
    session = null
    useChatStore.setState({ peerTyping: { C1: true } })

    vi.advanceTimersByTime(8_000)

    expect(useChatStore.getState().peerTyping).toEqual({ C1: true })
  })
})

describe('catching up after a reconnect', () => {
  let session: ChatSession | null = null

  beforeEach(() => {
    useChatStore.getState().reset()
    signInAs('me')
  })

  afterEach(async () => {
    await session?.stop()
    session = null
    setChatApi(chatApi)
    vi.useRealTimers()
  })

  async function connectedSession(api: ChatApi) {
    const hubs = fakeHub()
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(1))
    return hubs.hub()
  }

  it('resends unconfirmed sends with their correlation id before syncing', async () => {
    const api = fakeApi()
    const hub = await connectedSession(api)
    loadConversations(1)
    vi.mocked(hub.sendMessage).mockRejectedValueOnce(new Error('Invocation canceled due to the underlying connection being closed.'))
    await useChatStore.getState().send('C1', 'Hello')
    const correlationId = Object.keys(useChatStore.getState().outbox)[0]
    vi.mocked(hub.sendMessage).mockResolvedValueOnce({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })

    hub.emit('reconnected')

    await vi.waitFor(() => expect(api.sync).toHaveBeenCalledTimes(1))
    expect(hub.sendMessage).toHaveBeenLastCalledWith(expect.objectContaining({ correlationId, content: 'Hello' }))
    expect(vi.mocked(hub.sendMessage).mock.invocationCallOrder.at(-1)!).toBeLessThan(
      vi.mocked(api.sync).mock.invocationCallOrder[0],
    )
  })

  it('syncs at most 100 conversations per request', async () => {
    const api = fakeApi()
    const hub = await connectedSession(api)
    loadConversations(101)

    hub.emit('reconnected')

    await vi.waitFor(() => expect(api.sync).toHaveBeenCalledTimes(2))
    expect(vi.mocked(api.sync).mock.calls.map(([checkpoints]) => checkpoints.length)).toEqual([100, 1])
  })

  it('reloads an incomplete conversation and the chat list', async () => {
    const api = fakeApi({
      sync: vi.fn().mockResolvedValue({
        conversations: [
          { conversation_id: 'C1', status: 'ok', new_messages: [], changed_messages: [], pending_messages: [], is_complete: false },
        ],
      }),
    })
    const hub = await connectedSession(api)
    loadConversations(1)

    hub.emit('reconnected')

    await vi.waitFor(() => expect(api.getMessages).toHaveBeenCalledWith('C1', null, undefined))
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(2))
  })

  it('ends with one saved copy of a send that was cut off by the disconnect', async () => {
    const api = fakeApi({
      sync: vi.fn().mockResolvedValue({
        conversations: [
          {
            conversation_id: 'C1',
            status: 'ok',
            new_messages: [],
            changed_messages: [],
            pending_messages: [
              { id: messageId(7), conversation_id: 'C1', sender_id: 'me', content: 'Hello', replied_to: null, created_at: '2026-12-30T12:00:00Z' },
            ],
            is_complete: true,
          },
        ],
      }),
    })
    const hub = await connectedSession(api)
    loadConversations(1)
    vi.mocked(hub.sendMessage).mockRejectedValueOnce(new Error('Invocation canceled due to the underlying connection being closed.'))
    await useChatStore.getState().send('C1', 'Hello')
    vi.mocked(hub.sendMessage).mockResolvedValueOnce({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })

    hub.emit('reconnected')
    await vi.waitFor(() => expect(api.sync).toHaveBeenCalled())
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(2))
    hub.emit('messageProcessed', { messageId: messageId(7), conversationId: 'C1', status: 'persisted', reason: null })

    const conversation = useChatStore.getState().messages.C1
    const copies = conversation.order.filter((id) => conversation.byId[id].content === 'Hello')
    expect(copies).toEqual([messageId(7)])
    expect(conversation.byId[messageId(7)].status).toBe('saved')
    expect(useChatStore.getState().outbox).toEqual({})
  })

  it('syncs from where it was when the connection came back, not past messages that arrive meanwhile', async () => {
    const api = fakeApi()
    const hub = await connectedSession(api)
    loadConversations(1)
    vi.mocked(hub.sendMessage).mockRejectedValueOnce(new Error('Invocation canceled due to the underlying connection being closed.'))
    await useChatStore.getState().send('C1', 'Hello')
    let finishResend!: (value: { messageId: string; createdAt: string }) => void
    vi.mocked(hub.sendMessage).mockReturnValueOnce(new Promise((resolve) => (finishResend = resolve)))

    hub.emit('reconnected')
    await vi.waitFor(() => expect(hub.sendMessage).toHaveBeenCalledTimes(2))
    hub.emit('messageReceived', received(10))
    hub.emit('messageProcessed', { messageId: messageId(10), conversationId: 'C1', status: 'persisted', reason: null })
    finishResend({ messageId: messageId(11), createdAt: '2026-12-30T12:00:00Z' })

    await vi.waitFor(() => expect(api.sync).toHaveBeenCalled())
    expect(vi.mocked(api.sync).mock.calls[0][0][0].last_seen_id).toBe(messageId(1))
  })

  it('ends the session instead of syncing when another user signed in since', async () => {
    const api = fakeApi()
    const hub = await connectedSession(api)
    loadConversations(1)
    const expired = vi.fn()
    const unsubscribe = onSessionExpired(expired)
    signInAs('someone-else')

    hub.emit('reconnected')

    await vi.waitFor(() => expect(expired).toHaveBeenCalled())
    unsubscribe()
    expect(api.sync).not.toHaveBeenCalled()
  })

  it('leaves the state alone when the sync fails', async () => {
    const api = fakeApi({ sync: vi.fn().mockRejectedValue(new Error('offline')) })
    const hub = await connectedSession(api)
    loadConversations(1)
    const before = useChatStore.getState().messages

    hub.emit('reconnected')

    await vi.waitFor(() => expect(api.sync).toHaveBeenCalled())
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(useChatStore.getState().messages).toBe(before)
  })
})

describe('reconnecting after the hub gives up', () => {
  let session: ChatSession | null = null

  beforeEach(() => {
    useChatStore.getState().reset()
    signInAs('me')
  })

  afterEach(async () => {
    await session?.stop()
    session = null
    setChatApi(chatApi)
  })

  it('tries again when the first start fails and the browser comes back online', async () => {
    const api = fakeApi()
    const hubs = fakeHub({ failFirstStart: true })
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })
    const hub = hubs.hub()
    await vi.waitFor(() => expect(hub.start).toHaveBeenCalledTimes(1))
    await vi.waitFor(() => expect(useChatStore.getState().connection).toBe('disconnected'))

    window.dispatchEvent(new Event('online'))

    await vi.waitFor(() => expect(hub.start).toHaveBeenCalledTimes(2))
  })

  it('starts again after the connection closes for good, then catches up', async () => {
    const api = fakeApi()
    const hubs = fakeHub()
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })
    const hub = hubs.hub()
    vi.mocked(hub.start).mockResolvedValue(undefined)
    await vi.waitFor(() => expect(api.listChannels).toHaveBeenCalledTimes(1))
    loadConversations(1)

    hub.emit('connectionChanged', 'disconnected')
    window.dispatchEvent(new Event('online'))

    await vi.waitFor(() => expect(hub.start).toHaveBeenCalledTimes(2))
    await vi.waitFor(() => expect(api.sync).toHaveBeenCalledTimes(1))
  })
})

describe('calls in the session', () => {
  let session: ChatSession | null = null

  beforeEach(() => {
    signInAs('me')
    useChatStore.getState().reset()
  })

  afterEach(async () => {
    await session?.stop()
    session = null
    setChatApi(chatApi)
  })

  const start = async () => {
    const hubs = fakeHub()
    session = startChatSession({ api: fakeApi(), createHub: hubs.createHub, me: 'me' })
    await vi.waitFor(() => expect(hubs.hub().start).toHaveBeenCalled())
    useChatStore.setState((state) => channelLoaded(state, channelDto({ conversation_id: 'C1' })))
    return hubs.hub()
  }

  const boundCall: ActiveCall = {
    callId: 'CALL1',
    conversationId: 'C1',
    peerId: 'peer-C1',
    direction: 'outgoing',
    phase: 'connected',
    bound: true,
    calleeReachable: true,
    reconnecting: false,
    muted: false,
    connectedAt: 1000,
    outcome: null,
    durationSeconds: null,
    problem: null,
  }
  const incoming = { callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' }

  it('routes an incoming call to the store and acknowledges it', async () => {
    const hub = await start()

    hub.emit('incomingCall', incoming)

    expect(useChatStore.getState().call).toMatchObject({ callId: 'CALL1', phase: 'ringing' })
    expect(hub.callRinging).toHaveBeenCalledWith({ callId: 'CALL1' })
  })

  it('rejoins the call after a reconnect', async () => {
    const hub = await start()
    useChatStore.setState({ call: boundCall })

    hub.emit('reconnected')

    expect(hub.rejoinCall).toHaveBeenCalledWith({ callId: 'CALL1' })
  })

  const restart = async (hub: Awaited<ReturnType<typeof start>>) => {
    vi.mocked(hub.start).mockResolvedValue(undefined)
    hub.emit('connectionChanged', 'disconnected')
    window.dispatchEvent(new Event('online'))
    await vi.waitFor(() => expect(hub.start).toHaveBeenCalledTimes(2))
    await new Promise((resolve) => setTimeout(resolve, 0))
  }

  it('rejoins the call after the session starts again', async () => {
    const hub = await start()
    useChatStore.setState({ call: boundCall })

    await restart(hub)

    await vi.waitFor(() => expect(hub.rejoinCall).toHaveBeenCalledWith({ callId: 'CALL1' }))
  })

  it.each<[string, ActiveCall | null]>([
    ['no call', null],
    ['an ended call', { ...boundCall, phase: 'ended' }],
  ])('does not rejoin after a restart with %s', async (_, held) => {
    const hub = await start()
    useChatStore.setState({ call: held })

    await restart(hub)

    expect(hub.rejoinCall).not.toHaveBeenCalled()
  })

  it('ends the call locally when the rejoin finds it gone', async () => {
    const hub = await start()
    vi.mocked(hub.rejoinCall).mockRejectedValueOnce(
      new Error("An unexpected error occurred invoking 'RejoinCall' on the server. HubException: not_found"),
    )
    useChatStore.setState({ call: boundCall })

    hub.emit('reconnected')

    await vi.waitFor(() => expect(useChatStore.getState().call?.phase).toBe('ended'))
  })

  it('ends the call on pagehide', async () => {
    const hub = await start()
    hub.emit('incomingCall', incoming)

    window.dispatchEvent(new Event('pagehide'))
    expect(hub.endCallOnExit).not.toHaveBeenCalled()

    useChatStore.setState({ call: boundCall })
    window.dispatchEvent(new Event('pagehide'))

    expect(hub.endCallOnExit).toHaveBeenCalledWith({ callId: 'CALL1' })
  })

  it("loads an unknown caller's chat", async () => {
    const api = fakeApi()
    const hubs = fakeHub()
    session = startChatSession({ api, createHub: hubs.createHub, me: 'me' })
    await vi.waitFor(() => expect(hubs.hub().start).toHaveBeenCalled())

    hubs.hub().emit('incomingCall', { callId: 'CALL1', conversationId: 'C9', callerId: 'peer-C9' })

    await vi.waitFor(() => expect(api.getConversation).toHaveBeenCalledWith('C9'))
  })

  it('releases the call on stop', async () => {
    const hub = await start()
    useChatStore.setState({ call: boundCall })

    await session!.stop()
    session = null
    hub.emit('incomingCall', incoming)

    expect(useChatStore.getState().call).toBeNull()
    expect(callController()).toBeNull()
  })
})

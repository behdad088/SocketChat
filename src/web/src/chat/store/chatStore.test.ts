import { afterEach, describe, expect, it, vi } from 'vitest'
import { ChatApiError, chatApi } from '../api/chatApi.ts'
import type { ChatHub } from '../api/hubClient.ts'
import { setChatApi, setChatHub, useChatStore } from './chatStore.ts'
import { historyLoaded, messageReceived } from './reducers/messages.ts'
import { callHubMethods, channelDto, messageDto, messageId, received } from '../../test/chatFixtures.ts'

function loadedWith(numbers: number[], nextBefore: string | null) {
  useChatStore.getState().startSession('me')
  useChatStore.setState((store) =>
    historyLoaded(store, 'C1', { messages: numbers.map((n) => messageDto(n)), next_before: nextBefore }, true),
  )
}

function page(numbers: number[], nextBefore: string | null) {
  return { messages: numbers.map((n) => messageDto(n)), next_before: nextBefore }
}

function hubWithTyping(typing: ChatHub['typing']): ChatHub {
  return {
    ...callHubMethods(),
    start: vi.fn(),
    stop: vi.fn(),
    sendMessage: vi.fn(),
    editMessage: vi.fn(),
    deleteMessage: vi.fn(),
    setReaction: vi.fn(),
    removeReaction: vi.fn(),
    typing,
  }
}

describe('useChatStore', () => {
  afterEach(() => {
    useChatStore.getState().reset()
    setChatApi(chatApi)
    setChatHub(null)
  })

  it("a reset does not block the next user's list load", async () => {
    const listChannels = vi
      .fn()
      .mockReturnValueOnce(new Promise(() => {}))
      .mockResolvedValue({ items: [], next_cursor: null })
    setChatApi({ ...chatApi, listChannels })
    useChatStore.getState().startSession('first')
    void useChatStore.getState().loadList('active', false)
    useChatStore.getState().reset()
    useChatStore.getState().startSession('second')

    await useChatStore.getState().loadList('active', false)

    expect(listChannels).toHaveBeenCalledTimes(2)
  })

  it('startChatByEmail drops a result from a previous session', async () => {
    let resolveStart!: (conversationId: string) => void
    const getConversation = vi.fn()
    setChatApi({
      ...chatApi,
      findUserByEmail: vi.fn().mockResolvedValue({ user_id: 'peer', display_name: 'Peer', username: 'peer' }),
      startConversation: vi.fn().mockReturnValueOnce(new Promise((resolve) => (resolveStart = resolve))),
      getConversation,
    })
    useChatStore.getState().startSession('me')
    const started = useChatStore.getState().startChatByEmail('peer@test.com')
    await vi.waitFor(() => expect(resolveStart).toBeDefined())
    useChatStore.getState().reset()
    useChatStore.getState().startSession('other')

    resolveStart('C1')

    expect((await started).outcome).toBe('cancelled')
    expect(getConversation).not.toHaveBeenCalled()
    expect(useChatStore.getState().channels).toEqual({})
  })

  it('the same user signing in again is not blocked by their own earlier list load', async () => {
    const listChannels = vi
      .fn()
      .mockReturnValueOnce(new Promise(() => {}))
      .mockResolvedValue({ items: [], next_cursor: null })
    setChatApi({ ...chatApi, listChannels })
    useChatStore.getState().startSession('me')
    void useChatStore.getState().loadList('active', false)
    useChatStore.getState().reset()
    useChatStore.getState().startSession('me')

    await useChatStore.getState().loadList('active', false)

    expect(listChannels).toHaveBeenCalledTimes(2)
  })

  it('a result from the previous session of the same user is dropped', async () => {
    let resolveFirst!: (page: unknown) => void
    const listChannels = vi
      .fn()
      .mockReturnValueOnce(new Promise((resolve) => (resolveFirst = resolve)))
      .mockReturnValue(new Promise(() => {}))
    setChatApi({ ...chatApi, listChannels })
    useChatStore.getState().startSession('me')
    const first = useChatStore.getState().loadList('active', false)
    expect(listChannels).toHaveBeenCalledTimes(1)
    useChatStore.getState().reset()
    useChatStore.getState().startSession('me')

    resolveFirst({ items: [channelDto({ conversation_id: 'C1' })], next_cursor: null })
    await first

    expect(useChatStore.getState().channels).toEqual({})
  })

  it('send passes repliedTo to the hub', async () => {
    const sendMessage = vi.fn().mockResolvedValue({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })
    setChatHub({ ...hubWithTyping(vi.fn()), sendMessage })
    useChatStore.getState().startSession('me')
    useChatStore.getState().setConnection('connected')

    await useChatStore.getState().send('C1', 'Test', messageId(1))

    expect(sendMessage).toHaveBeenCalledWith(expect.objectContaining({ repliedTo: messageId(1) }))
  })

  it('retry passes the original repliedTo again', async () => {
    const sendMessage = vi
      .fn()
      .mockRejectedValueOnce(new Error('unavailable'))
      .mockResolvedValue({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })
    setChatHub({ ...hubWithTyping(vi.fn()), sendMessage })
    useChatStore.getState().startSession('me')
    useChatStore.getState().setConnection('connected')
    await useChatStore.getState().send('C1', 'Test', messageId(1))
    const [correlationId] = Object.keys(useChatStore.getState().outbox)

    await useChatStore.getState().retry(correlationId)

    expect(sendMessage).toHaveBeenCalledTimes(2)
    expect(sendMessage.mock.calls[1][0]).toMatchObject({ repliedTo: messageId(1), correlationId })
  })

  it('loadQuoted fetches once while a fetch is in flight', async () => {
    const getMessage = vi.fn().mockResolvedValue(messageDto(1))
    setChatApi({ ...chatApi, getMessage })
    useChatStore.getState().startSession('me')

    await Promise.all([useChatStore.getState().loadQuoted(messageId(1)), useChatStore.getState().loadQuoted(messageId(1))])

    expect(getMessage).toHaveBeenCalledTimes(1)
    expect(useChatStore.getState().quoted[messageId(1)]).toMatchObject({ content: 'Message 1' })
  })

  it('loadQuoted caches a 404 as missing', async () => {
    setChatApi({ ...chatApi, getMessage: vi.fn().mockResolvedValue(null) })
    useChatStore.getState().startSession('me')

    await useChatStore.getState().loadQuoted(messageId(1))

    expect(useChatStore.getState().quoted[messageId(1)]).toBe('missing')
  })

  it('loadQuoted caches a failed fetch as failed', async () => {
    setChatApi({ ...chatApi, getMessage: vi.fn().mockRejectedValue(new Error('offline')) })
    useChatStore.getState().startSession('me')

    await useChatStore.getState().loadQuoted(messageId(1))

    expect(useChatStore.getState().quoted[messageId(1)]).toBe('failed')
  })

  it('a quote fetched in the previous session is dropped', async () => {
    let resolveFirst!: (dto: unknown) => void
    const getMessage = vi.fn().mockReturnValue(new Promise((resolve) => (resolveFirst = resolve)))
    setChatApi({ ...chatApi, getMessage })
    useChatStore.getState().startSession('me')
    const first = useChatStore.getState().loadQuoted(messageId(1))
    useChatStore.getState().reset()
    useChatStore.getState().startSession('me')

    resolveFirst(messageDto(1))
    await first

    expect(useChatStore.getState().quoted).toEqual({})
  })

  it('sendTyping sends through the hub when connected', () => {
    const typing = vi.fn().mockResolvedValue(undefined)
    setChatHub(hubWithTyping(typing))
    useChatStore.getState().setConnection('connected')

    useChatStore.getState().sendTyping('C1', true)

    expect(typing).toHaveBeenCalledWith({ conversationId: 'C1', isTyping: true })
  })

  it('sendTyping does nothing while disconnected', () => {
    const typing = vi.fn().mockResolvedValue(undefined)
    setChatHub(hubWithTyping(typing))
    useChatStore.getState().setConnection('disconnected')

    expect(() => useChatStore.getState().sendTyping('C1', true)).not.toThrow()
    expect(typing).not.toHaveBeenCalled()
  })

  it('sendTyping swallows a rejected send', async () => {
    const typing = vi.fn().mockRejectedValue(new Error('closed'))
    setChatHub(hubWithTyping(typing))
    useChatStore.getState().setConnection('connected')

    useChatStore.getState().sendTyping('C1', true)
    await Promise.resolve()

    expect(typing).toHaveBeenCalledTimes(1)
  })

  describe('findMessage', () => {
    const find = (id: string, signal = new AbortController().signal) =>
      useChatStore.getState().findMessage('C1', id, signal)

    it('findMessage returns found at once for a loaded message', async () => {
      const getMessages = vi.fn()
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))

      expect(await find(messageId(300))).toBe('found')
      expect(getMessages).not.toHaveBeenCalled()
    })

    it('findMessage pages back 100 at a time until the message appears', async () => {
      const getMessages = vi
        .fn()
        .mockResolvedValueOnce(page([250], messageId(250)))
        .mockResolvedValueOnce(page([150], messageId(150)))
        .mockResolvedValueOnce(page([50], messageId(50)))
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))

      expect(await find(messageId(50))).toBe('found')
      expect(getMessages.mock.calls).toEqual([
        ['C1', messageId(300), 100],
        ['C1', messageId(250), 100],
        ['C1', messageId(150), 100],
      ])
    })

    it('findMessage returns missing at the start of history', async () => {
      const getMessages = vi.fn().mockResolvedValue(page([250], null))
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))

      expect(await find(messageId(50))).toBe('missing')
      expect(getMessages).toHaveBeenCalledTimes(1)
    })

    it('findMessage returns missing without paging for an id newer than the oldest loaded', async () => {
      const getMessages = vi.fn()
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 310], messageId(300))

      expect(await find(messageId(305))).toBe('missing')
      expect(getMessages).not.toHaveBeenCalled()
    })

    it('findMessage pages past an old message that sync merged before the loaded run', async () => {
      const getMessages = vi.fn().mockResolvedValueOnce(page([150], messageId(150)))
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))
      useChatStore.setState((store) =>
        historyLoaded(store, 'C1', { messages: [messageDto(10)], next_before: messageId(300) }, false),
      )

      expect(await find(messageId(150))).toBe('found')
      expect(getMessages).toHaveBeenCalledTimes(1)
    })

    it('findMessage returns missing at once for a quote the server reported missing', async () => {
      const getMessages = vi.fn()
      setChatApi({ ...chatApi, getMessages, getMessage: vi.fn().mockResolvedValue(null) })
      loadedWith([300, 301], messageId(300))
      await useChatStore.getState().loadQuoted(messageId(50))

      expect(await find(messageId(50))).toBe('missing')
      expect(getMessages).not.toHaveBeenCalled()
    })

    it('findMessage returns missing at once for a quote from another conversation', async () => {
      const getMessages = vi.fn()
      setChatApi({ ...chatApi, getMessages, getMessage: vi.fn().mockResolvedValue(messageDto(50, { conversation_id: 'C2' })) })
      loadedWith([300, 301], messageId(300))
      await useChatStore.getState().loadQuoted(messageId(50))

      expect(await find(messageId(50))).toBe('missing')
      expect(getMessages).not.toHaveBeenCalled()
    })

    it('findMessage returns failed when a page fails', async () => {
      setChatApi({ ...chatApi, getMessages: vi.fn().mockRejectedValue(new ChatApiError(429)) })
      loadedWith([300, 301], messageId(300))

      expect(await find(messageId(50))).toBe('failed')
    })

    it('findMessage stops when aborted', async () => {
      const controller = new AbortController()
      const getMessages = vi.fn(async () => {
        controller.abort()
        return page([250], messageId(250))
      })
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))

      expect(await find(messageId(50), controller.signal)).toBe('cancelled')
      expect(getMessages).toHaveBeenCalledTimes(1)
    })

    it('findMessage waits for the opening page', async () => {
      let resolvePage!: (value: ReturnType<typeof page>) => void
      const getMessages = vi.fn().mockReturnValueOnce(new Promise((resolve) => (resolvePage = resolve)))
      setChatApi({ ...chatApi, getMessages })
      useChatStore.getState().startSession('me')
      useChatStore.setState((store) => messageReceived(store, received(301, { conversationId: 'C1' })))
      const opening = useChatStore.getState().loadHistory('C1', false)

      const found = find(messageId(250))
      resolvePage(page([250, 300], messageId(250)))
      await opening

      expect(await found).toBe('found')
    })

    it('findMessage reports failed when the opening page fails', async () => {
      let rejectPage!: (reason: Error) => void
      const getMessages = vi.fn().mockReturnValueOnce(new Promise((_, reject) => (rejectPage = reject)))
      setChatApi({ ...chatApi, getMessages })
      useChatStore.getState().startSession('me')
      useChatStore.setState((store) => messageReceived(store, received(301, { conversationId: 'C1' })))
      const opening = useChatStore.getState().loadHistory('C1', false).catch(() => {})

      const found = find(messageId(250))
      rejectPage(new Error('offline'))
      await opening

      expect(await found).toBe('failed')
    })

    it('findMessage waits for a page already in flight', async () => {
      let resolvePage!: (value: ReturnType<typeof page>) => void
      const getMessages = vi.fn().mockReturnValueOnce(new Promise((resolve) => (resolvePage = resolve)))
      setChatApi({ ...chatApi, getMessages })
      loadedWith([300, 301], messageId(300))
      const scroll = useChatStore.getState().loadHistory('C1', true)

      const found = find(messageId(250))
      resolvePage(page([250], messageId(250)))
      await scroll

      expect(await found).toBe('found')
      expect(getMessages).toHaveBeenCalledTimes(1)
    })
  })
})

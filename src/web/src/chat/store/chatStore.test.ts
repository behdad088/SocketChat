import { afterEach, describe, expect, it, vi } from 'vitest'
import { chatApi } from '../api/chatApi.ts'
import type { ChatHub } from '../api/hubClient.ts'
import { setChatApi, setChatHub, useChatStore } from './chatStore.ts'
import { channelDto, messageDto, messageId } from '../../test/chatFixtures.ts'

function hubWithTyping(typing: ChatHub['typing']): ChatHub {
  return {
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
})

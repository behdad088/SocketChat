import { afterEach, describe, expect, it, vi } from 'vitest'
import { chatApi } from '../api/chatApi.ts'
import type { ChatHub } from '../api/hubClient.ts'
import { setChatApi, setChatHub, useChatStore } from './chatStore.ts'
import { channelDto } from '../../test/chatFixtures.ts'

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

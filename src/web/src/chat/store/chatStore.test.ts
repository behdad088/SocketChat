import { afterEach, describe, expect, it, vi } from 'vitest'
import { chatApi } from '../api/chatApi.ts'
import { setChatApi, useChatStore } from './chatStore.ts'

describe('useChatStore', () => {
  afterEach(() => {
    useChatStore.getState().reset()
    setChatApi(chatApi)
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
})

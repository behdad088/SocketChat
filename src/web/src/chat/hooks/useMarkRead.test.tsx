import { act, cleanup, render } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chatApi, type ChatApi } from '../api/chatApi.ts'
import { emptyChatData } from '../model.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { historyLoaded } from '../store/reducers/messages.ts'
import { channelDto, messageDto, messageId, received, seedChat } from '../../test/chatFixtures.ts'
import { useMarkRead } from './useMarkRead.ts'

function Reader() {
  useMarkRead('C1', true)
  return null
}

describe('useMarkRead', () => {
  let api: ChatApi

  beforeEach(() => {
    api = {
      ...chatApi,
      markRead: vi.fn().mockImplementation((_peer: string, id: string) =>
        Promise.resolve({
          conversation_id: 'C1',
          peer_user_id: 'peer-C1',
          state: 'active',
          is_pinned: false,
          last_read_message_id: id,
          unread_count: 0,
          peer_last_read_message_id: null,
        }),
      ),
    }
    setChatApi(api)
    const withChannel = channelLoaded(
      { ...emptyChatData, me: 'me', openConversationId: 'C1' },
      channelDto({ conversation_id: 'C1', last_read_message_id: messageId(1) }),
    )
    const state = historyLoaded(withChannel, 'C1', { messages: [messageDto(1)], next_before: null }, true)
    seedChat({ channels: state.channels, messages: state.messages, openConversationId: 'C1' })
  })

  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
    setChatApi(chatApi)
  })

  it('leaves a message that arrives in a background window unread until the window has focus', async () => {
    const hasFocus = vi.spyOn(document, 'hasFocus').mockReturnValue(false)
    render(<Reader />)

    act(() => {
      useChatStore.getState().receiveMessage(received(2))
      useChatStore.getState().applyProcessed({ messageId: messageId(2), conversationId: 'C1', status: 'persisted', reason: null })
    })
    expect(api.markRead).not.toHaveBeenCalled()

    hasFocus.mockReturnValue(true)
    await act(async () => {
      window.dispatchEvent(new Event('focus'))
    })

    expect(api.markRead).toHaveBeenCalledTimes(1)
    expect(api.markRead).toHaveBeenCalledWith('peer-C1', messageId(2))
  })
})

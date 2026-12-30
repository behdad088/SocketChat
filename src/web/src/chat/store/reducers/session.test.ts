import { beforeEach, describe, expect, it } from 'vitest'
import { emptyChatData } from '../../model.ts'
import { useChatStore } from '../chatStore.ts'

describe('session actions', () => {
  beforeEach(() => useChatStore.getState().reset())

  it('starts a session for the signed-in user', () => {
    useChatStore.getState().startSession('u1')

    const state = useChatStore.getState()
    expect(state.me).toBe('u1')
    expect(state.connection).toBe('connecting')
  })

  it('records the open conversation', () => {
    useChatStore.getState().setOpenConversation('C1')
    expect(useChatStore.getState().openConversationId).toBe('C1')
  })

  it('resets to empty', () => {
    useChatStore.getState().startSession('u1')
    useChatStore.getState().setConnection('connected')

    useChatStore.getState().reset()

    const { me, connection, channels, messages, outbox } = useChatStore.getState()
    expect({ me, connection, channels, messages, outbox }).toEqual({
      me: emptyChatData.me,
      connection: emptyChatData.connection,
      channels: {},
      messages: {},
      outbox: {},
    })
  })
})

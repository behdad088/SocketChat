import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData, type OutboxEntry } from '../../model.ts'
import { channelDto, messageId, received } from '../../../test/chatFixtures.ts'
import { selectChatList } from '../selectors.ts'
import { channelLoaded } from './channels.ts'
import { localId, messageProcessed, messageReceived } from './messages.ts'
import { retryStarted, sendAccepted, sendFailed, sendStarted } from './outbox.ts'

const base: ChatData = channelLoaded(
  { ...emptyChatData, me: 'me' },
  channelDto({ conversation_id: 'C1', last_message_id: messageId(1), last_message_at: '2026-12-30T09:00:00Z' }),
)

const entry: OutboxEntry = {
  correlationId: 'corr-1',
  conversationId: 'C1',
  content: 'Hello',
  tempId: 'local:corr-1',
  messageId: null,
  startedAt: Date.parse('2026-12-30T12:00:00Z'),
  repliedTo: null,
}

const accepted = { messageId: messageId(7), createdAt: '2026-12-30T12:00:01Z' }

describe('sendStarted', () => {
  it('adds a sending message at the end and updates the list row', () => {
    const state = sendStarted(messageReceived(base, received(2)), entry)

    expect(state.messages.C1.order.at(-1)).toBe('local:corr-1')
    expect(state.messages.C1.byId['local:corr-1']).toMatchObject({ status: 'sending', senderId: 'me', content: 'Hello', correlationId: 'corr-1' })
    expect(state.channels.C1).toMatchObject({ latestMessageBody: 'Hello', lastMessageAt: '2026-12-30T12:00:00.000Z' })
    expect(state.outbox['corr-1']).toEqual(entry)
  })

  it('two in-flight sends keep their order', () => {
    const first = { ...entry, correlationId: 'b', tempId: localId(1_000, 'b'), startedAt: 1_000 }
    const second = { ...entry, correlationId: 'a', tempId: localId(2_000, 'a'), startedAt: 2_000 }

    const state = sendStarted(sendStarted(base, first), second)

    expect(state.messages.C1.order).toEqual([first.tempId, second.tempId])
  })
})

describe('sendStarted with a reply', () => {
  it('sendStarted shows the reply on the local message', () => {
    const state = sendStarted(base, { ...entry, repliedTo: messageId(1) })

    expect(state.messages.C1.byId['local:corr-1'].repliedTo).toBe(messageId(1))
  })
})

describe('sendAccepted', () => {
  it('moves the message to its id, pending, keeping the correlation id', () => {
    const state = sendAccepted(sendStarted(base, entry), 'corr-1', accepted)

    expect(state.messages.C1.byId['local:corr-1']).toBeUndefined()
    expect(state.messages.C1.byId[messageId(7)]).toMatchObject({ status: 'pending', correlationId: 'corr-1', createdAt: accepted.createdAt })
    expect(state.messages.C1.order).toEqual([messageId(7)])
    expect(state.channels.C1.lastMessageId).toBe(messageId(7))
    expect(state.outbox['corr-1'].messageId).toBe(messageId(7))
  })

  it('marks it saved when it was already processed', () => {
    const processed = messageProcessed(sendStarted(base, entry), {
      messageId: messageId(7),
      conversationId: 'C1',
      status: 'persisted',
      reason: null,
    })

    const state = sendAccepted(processed, 'corr-1', accepted)

    expect(state.messages.C1.byId[messageId(7)].status).toBe('saved')
    expect(state.outbox['corr-1']).toBeUndefined()
  })

  it('keeps one message when the hub echoed it before the invoke returned', () => {
    const echoed = messageReceived(sendStarted(base, entry), received(7, { senderId: 'me', content: 'Hello' }))

    const state = sendAccepted(echoed, 'corr-1', accepted)

    expect(state.messages.C1.order).toEqual([messageId(7)])
    expect(state.messages.C1.byId[messageId(7)].correlationId).toBe('corr-1')
  })
})

describe('sendFailed', () => {
  it.each(['unavailable', 'disconnected'] as const)('marks the message failed on %s', (code) => {
    const state = sendFailed(sendStarted(base, entry), 'corr-1', code)

    expect(state.messages.C1.byId['local:corr-1'].status).toBe('failed')
    expect(state.outbox['corr-1']).toBeDefined()
  })

  it('keeps a rate-limited send in the outbox as failed with its reason', () => {
    const state = sendFailed(sendStarted(base, entry), 'corr-1', 'rate_limited')

    expect(state.messages.C1.byId['local:corr-1']).toMatchObject({ status: 'failed', failureReason: 'rate_limited' })
    expect(state.outbox['corr-1']).toBeDefined()
  })

  it('marks the message rejected on not_allowed', () => {
    const state = sendFailed(sendStarted(base, entry), 'corr-1', 'not_allowed')

    expect(state.messages.C1.byId['local:corr-1']).toMatchObject({ status: 'rejected', failureReason: 'not_allowed' })
    expect(state.outbox['corr-1']).toBeUndefined()
  })
})

describe('retryStarted', () => {
  it('clears the rate-limit reason when the send is retried', () => {
    const refused = sendFailed(sendStarted(base, entry), 'corr-1', 'rate_limited')

    const state = retryStarted(refused, 'corr-1')

    expect(state.messages.C1.byId['local:corr-1'].status).toBe('sending')
    expect(state.messages.C1.byId['local:corr-1'].failureReason).toBeUndefined()
  })

  it('puts a failed message back on the clock and forgets its failure', () => {
    const failed = messageProcessed(sendAccepted(sendStarted(base, entry), 'corr-1', accepted), {
      messageId: messageId(7),
      conversationId: 'C1',
      status: 'failed',
      reason: null,
    })

    const state = retryStarted(failed, 'corr-1')

    expect(state.messages.C1.byId[messageId(7)].status).toBe('sending')
    expect(state.processed[messageId(7)]).toBeUndefined()
  })
})

describe('a new chat joins the list with its first message', () => {
  const empty = channelLoaded(
    base,
    channelDto({ conversation_id: 'NEW', last_message_id: null, last_message_at: null, latest_message_body: null }),
  )
  const newEntry = { ...entry, conversationId: 'NEW', correlationId: 'corr-2', tempId: 'local:corr-2' }
  const ids = (state: ChatData) => selectChatList(state, 'active', '').map((channel) => channel.conversationId)

  it('is not listed before it has a message', () => {
    expect(ids(empty)).toEqual(['C1'])
  })

  it('is listed first once your message is accepted', () => {
    const state = sendAccepted(sendStarted(empty, newEntry), 'corr-2', accepted)

    expect(ids(state)).toEqual(['NEW', 'C1'])
  })

  it('is listed first once a message from you arrives from another device', () => {
    const state = messageReceived(empty, received(8, { conversationId: 'NEW', senderId: 'me', createdAt: '2026-12-30T12:00:00Z' }))

    expect(ids(state)).toEqual(['NEW', 'C1'])
  })
})

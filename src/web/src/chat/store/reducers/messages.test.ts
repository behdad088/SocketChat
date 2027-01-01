import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData, type Message } from '../../model.ts'
import { channelDto, messageDto, messageId, received } from '../../../test/chatFixtures.ts'
import { channelLoaded } from './channels.ts'
import {
  canEditOrDelete,
  EDIT_WINDOW_MS,
  historyLoaded,
  messageProcessed,
  messageReceived,
  messageUpdated,
  readReceipt,
  toMessage,
} from './messages.ts'

const withChannel = (overrides: Parameters<typeof channelDto>[0] = { conversation_id: 'C1' }): ChatData =>
  channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ last_message_id: messageId(1), ...overrides }))

const order = (state: ChatData) => state.messages.C1.order

describe('historyLoaded', () => {
  it('keeps the messages in id order', () => {
    const state = historyLoaded(withChannel(), 'C1', { messages: [messageDto(3), messageDto(1), messageDto(2)], next_before: null }, true)

    expect(order(state)).toEqual([messageId(1), messageId(2), messageId(3)])
    expect(state.messages.C1.byId[messageId(1)].status).toBe('saved')
    expect(state.messages.C1.loaded).toBe(true)
  })

  it('merges an older page without duplicates and keeps its cursor', () => {
    const first = historyLoaded(withChannel(), 'C1', { messages: [messageDto(3), messageDto(4)], next_before: messageId(3) }, true)

    const state = historyLoaded(first, 'C1', { messages: [messageDto(1), messageDto(2), messageDto(3)], next_before: null }, false)

    expect(order(state)).toEqual([messageId(1), messageId(2), messageId(3), messageId(4)])
    expect(state.messages.C1.nextBefore).toBeNull()
  })

  it('drops loaded messages when replacing', () => {
    const first = historyLoaded(withChannel(), 'C1', { messages: [messageDto(1)], next_before: null }, true)

    const state = historyLoaded(first, 'C1', { messages: [messageDto(5)], next_before: messageId(5) }, true)

    expect(order(state)).toEqual([messageId(5)])
    expect(state.messages.C1.nextBefore).toBe(messageId(5))
  })

  it('keeps a live message newer than the page that replaces the history', () => {
    const live = messageProcessed(messageReceived(withChannel(), received(9)), {
      messageId: messageId(9),
      conversationId: 'C1',
      status: 'persisted',
      reason: null,
    })

    const state = historyLoaded(live, 'C1', { messages: [messageDto(5)], next_before: null }, true)

    expect(order(state)).toEqual([messageId(5), messageId(9)])
  })

  it('keeps an older page and a message that arrived while it loaded', () => {
    const first = historyLoaded(withChannel(), 'C1', { messages: [messageDto(3)], next_before: messageId(3) }, true)
    const live = messageReceived(first, received(9))

    const state = historyLoaded(live, 'C1', { messages: [messageDto(1), messageDto(2)], next_before: null }, false)

    expect(order(state)).toEqual([messageId(1), messageId(2), messageId(3), messageId(9)])
  })
})

describe('messageReceived', () => {
  it('changes nothing for a message already held', () => {
    const first = messageReceived(withChannel(), received(2))

    expect(messageReceived(first, received(2, { content: 'Changed' }))).toBe(first)
  })

  it('inserts a new message as pending and updates the list row', () => {
    const state = messageReceived(withChannel(), received(2, { content: 'Hi', createdAt: '2026-12-30T11:00:00Z' }))

    expect(state.messages.C1.byId[messageId(2)].status).toBe('pending')
    expect(state.channels.C1).toMatchObject({
      lastMessageId: messageId(2),
      lastMessageAt: '2026-12-30T11:00:00Z',
      latestMessageBody: 'Hi',
      unreadCount: 1,
    })
  })

  it('counts a message in the open chat as unread until it is marked read', () => {
    const open = messageReceived({ ...withChannel(), openConversationId: 'C1' }, received(2))

    const left = { ...open, openConversationId: null }

    expect(left.channels.C1.unreadCount).toBe(1)
  })

  it('does not count your own message as unread', () => {
    const state = messageReceived(withChannel(), received(2, { senderId: 'me' }))

    expect(state.channels.C1.unreadCount).toBe(0)
  })

  it('keeps the row on a newer message when an older one arrives late', () => {
    const state = messageReceived(withChannel({ conversation_id: 'C1', last_message_id: messageId(5), latest_message_body: 'Newest' }), received(2))

    expect(state.channels.C1).toMatchObject({ lastMessageId: messageId(5), latestMessageBody: 'Newest' })
  })

  it('moves an archived chat back to the main list', () => {
    const state = messageReceived(withChannel({ conversation_id: 'C1', state: 'archived' }), received(2))

    expect(state.channels.C1.state).toBe('active')
  })

  it('leaves a muted chat muted', () => {
    const state = messageReceived(withChannel({ conversation_id: 'C1', state: 'muted' }), received(2))

    expect(state.channels.C1.state).toBe('muted')
  })

  it('inserts a message already processed as saved', () => {
    const processed = messageProcessed(withChannel(), {
      messageId: messageId(2),
      conversationId: 'C1',
      status: 'persisted',
      reason: null,
    })

    const state = messageReceived(processed, received(2))

    expect(state.processed[messageId(2)]).toBe('persisted')
    expect(state.messages.C1.byId[messageId(2)].status).toBe('saved')
  })
})

describe('messageProcessed', () => {
  const held = messageReceived(withChannel(), received(2, { senderId: 'me' }))
  const processed = (status: 'persisted' | 'rejected' | 'failed', reason: string | null = null) =>
    messageProcessed(held, { messageId: messageId(2), conversationId: 'C1', status, reason })

  it('marks a persisted message saved', () => {
    expect(processed('persisted').messages.C1.byId[messageId(2)].status).toBe('saved')
  })

  it('marks a rejected message rejected with the reason', () => {
    expect(processed('rejected', 'not_allowed').messages.C1.byId[messageId(2)]).toMatchObject({
      status: 'rejected',
      failureReason: 'not_allowed',
    })
  })

  it('marks a failed message failed', () => {
    expect(processed('failed').messages.C1.byId[messageId(2)].status).toBe('failed')
  })

  it('saves two messages processed in reverse order and keeps them in id order', () => {
    const both = messageReceived(messageReceived(withChannel(), received(2, { senderId: 'me' })), received(3, { senderId: 'me' }))

    const state = [messageId(3), messageId(2)].reduce(
      (current, id) => messageProcessed(current, { messageId: id, conversationId: 'C1', status: 'persisted', reason: null }),
      both,
    )

    expect(order(state)).toEqual([messageId(2), messageId(3)])
    expect(state.messages.C1.byId[messageId(2)].status).toBe('saved')
    expect(state.messages.C1.byId[messageId(3)].status).toBe('saved')
  })
})

describe('readReceipt', () => {
  it('sets the peer\'s read position', () => {
    const state = readReceipt(withChannel(), { conversationId: 'C1', readerId: 'peer-C1', lastReadMessageId: messageId(4) })

    expect(state.channels.C1.peerLastReadMessageId).toBe(messageId(4))
  })

  it('ignores your own read position from another device', () => {
    const state = withChannel()

    expect(readReceipt(state, { conversationId: 'C1', readerId: 'me', lastReadMessageId: messageId(4) })).toBe(state)
  })
})

describe('messageUpdated', () => {
  const held = historyLoaded(
    withChannel({ conversation_id: 'C1', last_message_id: messageId(2) }),
    'C1',
    { messages: [messageDto(1), messageDto(2, { revision_id: messageId(50) })], next_before: null },
    true,
  )

  it('replaces a held message with a newer revision', () => {
    const state = messageUpdated(held, received(1, { revisionId: messageId(60), content: 'Changed', isEdited: true }))

    expect(state.messages.C1.byId[messageId(1)]).toMatchObject({ content: 'Changed', isEdited: true, revisionId: messageId(60), status: 'saved' })
  })

  it('ignores the same or an older revision', () => {
    expect(messageUpdated(held, received(2, { revisionId: messageId(50), content: 'Same' }))).toBe(held)
    expect(messageUpdated(held, received(2, { revisionId: messageId(40), content: 'Older' }))).toBe(held)
  })

  it('ignores a message it does not hold', () => {
    expect(messageUpdated(held, received(9, { revisionId: messageId(60) }))).toBe(held)
  })

  it('updates the list preview when the newest message changes', () => {
    const edited = messageUpdated(held, received(2, { revisionId: messageId(60), content: 'Changed' }))
    const deleted = messageUpdated(edited, received(2, { revisionId: messageId(70), content: '', isDeleted: true }))

    expect(edited.channels.C1.latestMessageBody).toBe('Changed')
    expect(deleted.channels.C1.latestMessageBody).toBe('This message was deleted')
  })

  it('leaves the preview alone when an older message changes', () => {
    const state = messageUpdated(held, received(1, { revisionId: messageId(60), content: 'Changed' }))

    expect(state.channels.C1.latestMessageBody).toBe(held.channels.C1.latestMessageBody)
  })
})

describe('canEditOrDelete', () => {
  const createdAt = Date.parse('2026-12-30T12:00:00Z')
  const own: Message = {
    ...historyLoaded(withChannel(), 'C1', { messages: [messageDto(1, { sender_id: 'me', created_at: '2026-12-30T12:00:00Z' })], next_before: null }, true)
      .messages.C1.byId[messageId(1)],
  }

  it('allows your own saved message within 15 minutes', () => {
    expect(canEditOrDelete(own, 'me', createdAt + EDIT_WINDOW_MS - 1)).toBe(true)
  })

  it('refuses at 15 minutes', () => {
    expect(canEditOrDelete(own, 'me', createdAt + EDIT_WINDOW_MS)).toBe(false)
  })

  it('refuses someone else\'s, a pending and a deleted message', () => {
    expect(canEditOrDelete(own, 'someone-else', createdAt)).toBe(false)
    expect(canEditOrDelete({ ...own, status: 'pending' }, 'me', createdAt)).toBe(false)
    expect(canEditOrDelete({ ...own, isDeleted: true }, 'me', createdAt)).toBe(false)
  })
})

describe('toMessage', () => {
  it('keeps replied_to from a DTO, a notification and a pending message', () => {
    const pending = {
      id: messageId(3),
      conversation_id: 'C1',
      sender_id: 'me',
      content: 'Test',
      replied_to: messageId(1),
      created_at: '2026-12-30T10:00:03Z',
      kind: 'text' as const,
    }

    expect(toMessage(messageDto(2, { replied_to: messageId(1) }), 'saved').repliedTo).toBe(messageId(1))
    expect(toMessage(received(2, { repliedTo: messageId(1) }), 'saved').repliedTo).toBe(messageId(1))
    expect(toMessage(pending, 'pending').repliedTo).toBe(messageId(1))
  })
})

const callEntry = (n: number, outcome: string, senderId = 'peer-C1') =>
  received(n, { senderId, content: '', kind: 'call', call: { callId: 'call-1', outcome, durationSeconds: null } })

describe('messageReceived with call entries', () => {
  it.each(['missed', 'busy'])('counts a %s call from the peer as unread', (outcome) => {
    const state = messageReceived(withChannel(), callEntry(2, outcome))

    expect(state.channels.C1.unreadCount).toBe(1)
  })

  it.each(['completed', 'declined', 'failed'])('does not count a %s call as unread', (outcome) => {
    const state = messageReceived(withChannel(), callEntry(2, outcome))

    expect(state.channels.C1.unreadCount).toBe(0)
  })

  it('does not count your own missed call as unread', () => {
    const state = messageReceived(withChannel(), callEntry(2, 'missed', 'me'))

    expect(state.channels.C1.unreadCount).toBe(0)
  })

  it('shows a call on the list row', () => {
    const state = messageReceived(withChannel(), callEntry(2, 'missed'))

    expect(state.channels.C1.latestCall).toEqual({ callerId: 'peer-C1', outcome: 'missed', durationSeconds: null })
    expect(state.channels.C1.lastMessageId).toBe(messageId(2))
  })

  it('clears the call from the row on a newer text', () => {
    const state = messageReceived(messageReceived(withChannel(), callEntry(5, 'missed')), received(6))

    expect(state.channels.C1.latestCall).toBeNull()
    expect(state.channels.C1.latestMessageBody).toBe('Message 6')
  })

  it('keeps a newer text on the row when an older call arrives late', () => {
    const state = messageReceived(messageReceived(withChannel(), received(6)), callEntry(5, 'missed'))

    expect(state.channels.C1.latestCall).toBeNull()
    expect(state.channels.C1.lastMessageId).toBe(messageId(6))
  })
})

describe('toMessage with call entries', () => {
  it('maps the call from a DTO, a notification and a pending message', () => {
    const call = { call_id: 'call-1', outcome: 'completed', duration_seconds: 252 }
    const pending = {
      id: messageId(3),
      conversation_id: 'C1',
      sender_id: 'me',
      content: '',
      replied_to: null,
      created_at: '2026-12-30T10:00:03Z',
      kind: 'call' as const,
      call,
    }
    const expected = { callId: 'call-1', outcome: 'completed', durationSeconds: 252 }

    expect(toMessage(messageDto(2, { content: '', kind: 'call', call }), 'saved').call).toEqual(expected)
    expect(
      toMessage(received(2, { content: '', kind: 'call', call: { callId: 'call-1', outcome: 'completed', durationSeconds: 252 } }), 'saved').call,
    ).toEqual(expected)
    expect(toMessage(pending, 'pending').call).toEqual(expected)
  })

  it('gives a text message no call', () => {
    expect(toMessage(messageDto(2), 'saved').call).toBeNull()
    expect(toMessage(received(2), 'saved').call).toBeNull()
  })
})

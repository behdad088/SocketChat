import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData } from '../../model.ts'
import { channelDto, messageId, received } from '../../../test/chatFixtures.ts'
import { messageReceived } from './messages.ts'
import {
  channelLoaded,
  channelsLoaded,
  channelStateChanged,
  presenceChanged,
  toChannel,
} from './channels.ts'

const session: ChatData = { ...emptyChatData, me: 'me' }

describe('channelsLoaded', () => {
  it('stores the channels and the cursor', () => {
    const state = channelsLoaded(
      session,
      'active',
      { items: [channelDto({ conversation_id: 'C1' })], next_cursor: 'next' },
      true,
    )

    expect(state.channels.C1.peer.displayName).toBe('Test User')
    expect(state.lists.active).toEqual({ nextCursor: 'next', loaded: true, failed: false })
  })

  it('appends a further page', () => {
    const first = channelsLoaded(session, 'active', { items: [channelDto({ conversation_id: 'C1' })], next_cursor: 'next' }, true)

    const state = channelsLoaded(first, 'active', { items: [channelDto({ conversation_id: 'C2' })], next_cursor: null }, false)

    expect(Object.keys(state.channels).sort()).toEqual(['C1', 'C2'])
    expect(state.lists.active.nextCursor).toBeNull()
  })

  it('drops the list\'s previous channels when replacing', () => {
    const first = channelsLoaded(
      session,
      'active',
      { items: [channelDto({ conversation_id: 'C1' }), channelDto({ conversation_id: 'A1', state: 'archived' })], next_cursor: null },
      true,
    )

    const state = channelsLoaded(first, 'active', { items: [channelDto({ conversation_id: 'C2' })], next_cursor: null }, true)

    expect(Object.keys(state.channels).sort()).toEqual(['A1', 'C2'])
  })

  it('keeps the open channel when replacing', () => {
    const first = channelsLoaded(session, 'active', { items: [channelDto({ conversation_id: 'C1' })], next_cursor: null }, true)

    const state = channelsLoaded({ ...first, openConversationId: 'C1' }, 'active', { items: [], next_cursor: null }, true)

    expect(state.channels.C1).toBeDefined()
  })
})

describe('channelsLoaded replacing the list', () => {
  it('keeps a channel whose messages are held', () => {
    const held = messageReceived(channelLoaded(session, channelDto({ conversation_id: 'C9' })), received(1, { conversationId: 'C9' }))

    const state = channelsLoaded(held, 'active', { items: [], next_cursor: null }, true)

    expect(state.channels.C9).toBeDefined()
  })
})

describe('channelLoaded', () => {
  it('adds one channel', () => {
    const state = channelLoaded(session, channelDto({ conversation_id: 'C1', last_message_id: null }))

    expect(state.channels.C1.lastMessageId).toBeNull()
  })
})

describe('channelStateChanged', () => {
  const loaded = channelLoaded(session, channelDto({ conversation_id: 'C1', unread_count: 3 }))

  it('applies a REST channel state', () => {
    const state = channelStateChanged(loaded, {
      conversation_id: 'C1',
      peer_user_id: 'peer-C1',
      state: 'muted',
      is_pinned: true,
      last_read_message_id: '01JQ0000000000000000000002',
      unread_count: 0,
      peer_last_read_message_id: '01JQ0000000000000000000001',
    })

    expect(state.channels.C1).toMatchObject({
      state: 'muted',
      isPinned: true,
      unreadCount: 0,
      lastReadMessageId: '01JQ0000000000000000000002',
      peerLastReadMessageId: '01JQ0000000000000000000001',
    })
  })

  it('applies a hub channel update and keeps the peer\'s read position', () => {
    const withPeerRead = channelStateChanged(loaded, {
      conversation_id: 'C1',
      peer_user_id: 'peer-C1',
      state: 'active',
      is_pinned: false,
      last_read_message_id: null,
      unread_count: 3,
      peer_last_read_message_id: '01JQ0000000000000000000001',
    })

    const state = channelStateChanged(withPeerRead, {
      conversationId: 'C1',
      peerUserId: 'peer-C1',
      state: 'archived',
      isPinned: false,
      lastReadMessageId: '01JQ0000000000000000000002',
      unreadCount: 0,
    })

    expect(state.channels.C1).toMatchObject({
      state: 'archived',
      unreadCount: 0,
      lastReadMessageId: '01JQ0000000000000000000002',
      peerLastReadMessageId: '01JQ0000000000000000000001',
    })
  })

  it('ignores a channel that is not loaded', () => {
    const state = channelStateChanged(session, {
      conversationId: 'C9',
      peerUserId: 'peer-C9',
      state: 'muted',
      isPinned: false,
      lastReadMessageId: null,
      unreadCount: 0,
    })

    expect(state).toBe(session)
  })
})

describe('presenceChanged', () => {
  it('updates every channel with that peer', () => {
    const loaded = channelLoaded(session, channelDto({ conversation_id: 'C1' }))

    const state = presenceChanged(loaded, {
      userId: 'peer-C1',
      isOnline: true,
      lastOnline: '2026-12-30T12:00:00Z',
    })

    expect(state.channels.C1.peer).toMatchObject({ isOnline: true, lastOnline: '2026-12-30T12:00:00Z' })
  })

  it('ignores unknown users', () => {
    const loaded = channelLoaded(session, channelDto({ conversation_id: 'C1' }))

    const state = presenceChanged(loaded, { userId: 'someone-else', isOnline: true, lastOnline: null })

    expect(state).toBe(loaded)
  })
})

describe('channelLoaded after a message arrived for an unknown chat', () => {
  it('keeps the held message as the latest and counts it unread', () => {
    const held = messageReceived(session, received(5, { conversationId: 'C1', senderId: 'peer-C1', content: 'First' }))

    const state = channelLoaded(
      held,
      channelDto({ conversation_id: 'C1', last_message_id: null, last_message_at: null, latest_message_body: null }),
    )

    expect(state.channels.C1).toMatchObject({ lastMessageId: messageId(5), latestMessageBody: 'First', unreadCount: 1 })
  })

  it('does not count a message the server already has', () => {
    const held = messageReceived(session, received(5, { conversationId: 'C1' }))

    const state = channelLoaded(held, channelDto({ conversation_id: 'C1', last_message_id: messageId(5), unread_count: 1 }))

    expect(state.channels.C1.unreadCount).toBe(1)
  })
})

describe('call entries on the chat list', () => {
  it('toChannel maps the latest call', () => {
    const call = channelDto({
      conversation_id: 'C1',
      latest_call: { caller_id: 'me', outcome: 'missed', duration_seconds: null },
    })

    expect(toChannel(call).latestCall).toEqual({ callerId: 'me', outcome: 'missed', durationSeconds: null })
    expect(toChannel(channelDto({ conversation_id: 'C1' })).latestCall).toBeNull()
  })

  const callEntry = (n: number, outcome: string, senderId = 'peer-C1') =>
    received(n, {
      conversationId: 'C1',
      senderId,
      content: '',
      kind: 'call',
      call: { callId: `call-${n}`, outcome, durationSeconds: null },
    })

  it.each([
    ['completed', 0],
    ['missed', 1],
    ['busy', 1],
    ['declined', 0],
    ['failed', 0],
  ])('channelLoaded counts an unsaved %s call from the peer as %i unread', (outcome, unread) => {
    const held = messageReceived(session, callEntry(8, outcome))

    const state = channelLoaded(held, channelDto({ conversation_id: 'C1', last_message_id: messageId(1), unread_count: 0 }))

    expect(state.channels.C1.unreadCount).toBe(unread)
    expect(state.channels.C1.latestCall?.outcome).toBe(outcome)
  })

  it("channelLoaded doesn't count my own missed call", () => {
    const held = messageReceived(session, callEntry(8, 'missed', 'me'))

    const state = channelLoaded(held, channelDto({ conversation_id: 'C1', last_message_id: messageId(1), unread_count: 0 }))

    expect(state.channels.C1.unreadCount).toBe(0)
  })
})

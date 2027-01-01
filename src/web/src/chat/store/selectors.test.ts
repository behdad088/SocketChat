import { describe, expect, it } from 'vitest'
import { emptyChatData, type Message } from '../model.ts'
import { channelDto, messageId } from '../../test/chatFixtures.ts'
import { channelsLoaded } from './reducers/channels.ts'
import { isEmailAddress, selectChatList, selectTick } from './selectors.ts'

const peer = (name: string) => ({ ...channelDto({ conversation_id: 'x' }).peer, user_id: `peer-${name}`, display_name: name })

const state = channelsLoaded(
  { ...emptyChatData, me: 'me' },
  'active',
  {
    items: [
      channelDto({ conversation_id: 'OLD', peer: peer('Test Old'), last_message_at: '2026-12-28T10:00:00Z' }),
      channelDto({ conversation_id: 'NEW', peer: peer('Test New'), last_message_at: '2026-12-30T10:00:00Z' }),
      channelDto({ conversation_id: 'PIN', peer: peer('Test Pinned'), is_pinned: true, last_message_at: '2026-12-01T10:00:00Z' }),
      channelDto({ conversation_id: 'MUTE', peer: peer('Test Muted'), state: 'muted', last_message_at: '2026-12-29T10:00:00Z' }),
      channelDto({ conversation_id: 'ARCH', peer: peer('Test Archived'), state: 'archived' }),
      channelDto({ conversation_id: 'EMPTY', peer: peer('Test Empty'), last_message_id: null, last_message_at: null, latest_message_body: null }),
    ],
    next_cursor: null,
  },
  true,
)

const ids = (list: { conversationId: string }[]) => list.map((channel) => channel.conversationId)

describe('selectChatList', () => {
  it('puts pinned first, then the newest message, and leaves out archived and empty chats', () => {
    expect(ids(selectChatList(state, 'active', ''))).toEqual(['PIN', 'NEW', 'MUTE', 'OLD'])
  })

  it('returns only archived chats for the archived list', () => {
    expect(ids(selectChatList(state, 'archived', ''))).toEqual(['ARCH'])
  })

  it('filters by display name, ignoring case', () => {
    expect(ids(selectChatList(state, 'active', 'new'))).toEqual(['NEW'])
  })
})

describe('isEmailAddress', () => {
  it.each([
    ['test@test.com', true],
    ['  test@test.com  ', true],
    ['test', false],
    ['test@', false],
    ['@test.com', false],
    ['test@test', false],
  ])('%s → %s', (text, expected) => {
    expect(isEmailAddress(text)).toBe(expected)
  })
})

describe('selectTick', () => {
  const channel = selectChatList(state, 'active', '')[0]
  const own = (status: Message['status'], id = messageId(5)): Message => ({
    id,
    conversationId: channel.conversationId,
    senderId: 'me',
    content: 'Hello',
    repliedTo: null,
    createdAt: '2026-12-30T10:00:00Z',
    revisionId: null,
    isEdited: false,
    isDeleted: false,
    reactions: [],
    call: null,
    status,
  })

  it.each(['sending', 'pending'] as const)('shows the clock while %s', (status) => {
    expect(selectTick(own(status), channel)).toBe('clock')
  })

  it('shows read when the peer has read up to it', () => {
    expect(selectTick(own('saved'), { ...channel, peerLastReadMessageId: messageId(5) })).toBe('read')
    expect(selectTick(own('saved'), { ...channel, peerLastReadMessageId: messageId(6) })).toBe('read')
  })

  it('shows sent when the peer has read only older messages', () => {
    expect(selectTick(own('saved'), { ...channel, peerLastReadMessageId: messageId(4) })).toBe('sent')
  })

  it('shows sent when the peer\'s read position is unknown', () => {
    expect(selectTick(own('saved'), { ...channel, peerLastReadMessageId: null })).toBe('sent')
  })

  it.each(['failed', 'rejected'] as const)('shows %s', (status) => {
    expect(selectTick(own(status), channel)).toBe(status)
  })
})

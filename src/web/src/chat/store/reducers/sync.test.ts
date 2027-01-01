import { describe, expect, it } from 'vitest'
import type { SyncConversationDto } from '../../api/types.ts'
import { emptyChatData, type ChatData, type OutboxEntry } from '../../model.ts'
import { MIN_ULID } from '../../ulid.ts'
import { channelDto, messageDto, messageId, received } from '../../../test/chatFixtures.ts'
import { channelLoaded } from './channels.ts'
import { historyLoaded, localId, messageProcessed, messageReceived } from './messages.ts'
import { sendAccepted, sendFailed, sendStarted } from './outbox.ts'
import { checkpoints, expireOldSends, settingsUpdated, synced, unconfirmedSends } from './sync.ts'

const loaded = (ids: number[], extra: Parameters<typeof messageDto>[1] = {}): ChatData =>
  historyLoaded(
    channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' })),
    'C1',
    { messages: ids.map((id) => messageDto(id, extra)), next_before: null },
    true,
  )

const ok = (overrides: Partial<SyncConversationDto> = {}): SyncConversationDto => ({
  conversation_id: 'C1',
  status: 'ok',
  new_messages: [],
  changed_messages: [],
  pending_messages: [],
  is_complete: true,
  ...overrides,
})

describe('checkpoints', () => {
  it('uses the newest saved message and the highest revision', () => {
    const state = historyLoaded(
      loaded([1, 2]),
      'C1',
      { messages: [messageDto(3, { revision_id: messageId(90) }), messageDto(4, { revision_id: messageId(80) })], next_before: null },
      false,
    )

    expect(checkpoints(state)).toEqual([
      { conversation_id: 'C1', last_seen_id: messageId(4), last_seen_revision_id: messageId(90) },
    ])
  })

  it('stays below the oldest pending message', () => {
    const state = messageReceived(messageReceived(loaded([1, 2, 5]), received(3)), received(6))

    expect(checkpoints(state)[0].last_seen_id).toBe(messageId(2))
  })

  it('a failed peer message bounds the checkpoint', () => {
    const withFailed = messageProcessed(messageReceived(loaded([1, 2]), received(3)), {
      messageId: messageId(3),
      conversationId: 'C1',
      status: 'failed',
      reason: null,
    })
    const state = historyLoaded(withFailed, 'C1', { messages: [messageDto(5)], next_before: null }, false)

    expect(checkpoints(state)[0].last_seen_id).toBe(messageId(2))
  })

  it('starts from the beginning when nothing saved is held', () => {
    const state = messageReceived(loaded([]), received(3))

    expect(checkpoints(state)[0]).toMatchObject({ last_seen_id: MIN_ULID, last_seen_revision_id: null })
  })

  it('skips conversations whose history is not loaded', () => {
    const state = messageReceived({ ...emptyChatData, me: 'me' }, received(3))

    expect(checkpoints(state)).toEqual([])
  })
})

describe('synced', () => {
  it('merges new, changed and pending messages without duplicates', () => {
    const { state } = synced(loaded([1, 2]), {
      conversations: [
        ok({
          new_messages: [messageDto(2), messageDto(3)],
          changed_messages: [messageDto(1, { revision_id: messageId(90), content: 'Changed', is_edited: true })],
          pending_messages: [
            { id: messageId(4), conversation_id: 'C1', sender_id: 'peer-C1', content: 'Pending', replied_to: null, created_at: '2026-12-30T10:00:04Z', kind: 'text' },
          ],
        }),
      ],
    })

    const conversation = state.messages.C1
    expect(conversation.order).toEqual([messageId(1), messageId(2), messageId(3), messageId(4)])
    expect(conversation.byId[messageId(1)]).toMatchObject({ content: 'Changed', revisionId: messageId(90) })
    expect(conversation.byId[messageId(3)].status).toBe('saved')
    expect(conversation.byId[messageId(4)].status).toBe('pending')
  })

  it('moves the next checkpoint below a pending message older than the newest held', () => {
    const { state } = synced(loaded([1, 2, 5]), {
      conversations: [
        ok({
          pending_messages: [
            { id: messageId(3), conversation_id: 'C1', sender_id: 'peer-C1', content: 'Late', replied_to: null, created_at: '2026-12-30T10:00:03Z', kind: 'text' },
          ],
        }),
      ],
    })

    expect(checkpoints(state)[0].last_seen_id).toBe(messageId(2))
  })

  it('saves a message held as pending when it comes back as new', () => {
    const { state } = synced(messageReceived(loaded([1]), received(2)), { conversations: [ok({ new_messages: [messageDto(2)] })] })

    expect(state.messages.C1.byId[messageId(2)].status).toBe('saved')
  })

  it('removes a conversation that no longer exists', () => {
    const { state } = synced(loaded([1]), { conversations: [{ conversation_id: 'C1', status: 'not_found' }] })

    expect(state.messages.C1).toBeUndefined()
    expect(state.channels.C1).toBeUndefined()
  })

  it('asks to reload an incomplete conversation', () => {
    const { reload } = synced(loaded([1]), { conversations: [ok({ is_complete: false })] })

    expect(reload).toEqual(['C1'])
  })


  it('sync removes the outbox entry of a saved message', () => {
    const entry: OutboxEntry = {
      correlationId: 'corr-1',
      conversationId: 'C1',
      content: 'test',
      tempId: localId(Date.parse('2026-12-30T12:00:00Z'), 'corr-1'),
      messageId: null,
      startedAt: Date.parse('2026-12-30T12:00:00Z'),
      repliedTo: null,
    }
    const sent = sendAccepted(sendStarted(loaded([1]), entry), 'corr-1', {
      messageId: messageId(7),
      createdAt: '2026-12-30T12:00:01Z',
    })

    const { state } = synced(sent, { conversations: [ok({ new_messages: [messageDto(7, { sender_id: 'me' })] })] })

    expect(state.outbox['corr-1']).toBeUndefined()
  })

  it('sync without peer_last_read clears the read state', () => {
    const withRead = synced(loaded([1]), { conversations: [ok({ peer_last_read_message_id: messageId(1) })] }).state
    const without = synced(withRead, { conversations: [ok()] }).state

    expect(withRead.channels.C1.peerLastReadMessageId).toBe(messageId(1))
    expect(without.channels.C1.peerLastReadMessageId).toBeNull()
  })
})

describe('unconfirmed sends', () => {
  const startedAt = Date.parse('2026-12-30T12:00:00Z')
  const entry: OutboxEntry = {
    correlationId: 'corr-1',
    conversationId: 'C1',
    content: 'Hello',
    tempId: localId(startedAt, 'corr-1'),
    messageId: null,
    startedAt,
    repliedTo: null,
  }
  const state = sendStarted(loaded([1]), entry)
  const minutes = (value: number) => startedAt + value * 60_000

  it('resends a reply with its target', () => {
    const reply = sendStarted(loaded([1]), { ...entry, repliedTo: messageId(1) })

    expect(unconfirmedSends(reply, minutes(1))[0].repliedTo).toBe(messageId(1))
  })

  it('resends a send younger than 10 minutes', () => {
    expect(unconfirmedSends(state, minutes(9) + 59_000)).toEqual([entry])
    expect(expireOldSends(state, minutes(9) + 59_000)).toBe(state)
  })

  it('marks a send of 10 minutes failed instead of resending it', () => {
    expect(unconfirmedSends(state, minutes(10))).toEqual([])
    expect(expireOldSends(state, minutes(10)).messages.C1.byId[entry.tempId].status).toBe('failed')
  })

  it('does not resend a rate-limited send after a reconnect', () => {
    const other = { ...entry, correlationId: 'corr-2', tempId: localId(startedAt, 'corr-2') }
    const both = sendStarted(sendStarted(loaded([1]), entry), other)
    const failed = sendFailed(sendFailed(both, 'corr-1', 'rate_limited'), 'corr-2', 'unavailable')

    expect(unconfirmedSends(failed, minutes(1))).toEqual([other])
  })

  it('does not resend a send that has its id', () => {
    const accepted = { ...state, outbox: { 'corr-1': { ...entry, messageId: messageId(7) } } }

    expect(unconfirmedSends(accepted, minutes(1))).toEqual([])
  })
})

describe('settingsUpdated', () => {
  it('sets read receipts', () => {
    expect(settingsUpdated({ ...emptyChatData, readReceipts: true }, { readReceipts: false }).readReceipts).toBe(false)
  })
})

describe('synced with call entries', () => {
  it('keeps the call on a pending entry', () => {
    const { state } = synced(loaded([1]), {
      conversations: [
        ok({
          pending_messages: [
            {
              id: messageId(2),
              conversation_id: 'C1',
              sender_id: 'peer-C1',
              content: '',
              replied_to: null,
              created_at: '2026-12-30T10:00:02Z',
              kind: 'call',
              call: { call_id: 'call-1', outcome: 'busy', duration_seconds: null },
            },
          ],
        }),
      ],
    })

    const held = state.messages.C1.byId[messageId(2)]
    expect(held.status).toBe('pending')
    expect(held.call?.outcome).toBe('busy')
  })
})

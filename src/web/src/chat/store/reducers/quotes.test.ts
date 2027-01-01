import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData } from '../../model.ts'
import { channelDto, messageDto, messageId, received } from '../../../test/chatFixtures.ts'
import { selectQuote } from '../selectors.ts'
import { channelLoaded } from './channels.ts'
import { historyLoaded, messageUpdated, toMessage } from './messages.ts'
import { quotedLoaded } from './quotes.ts'
import { connectionChanged } from './session.ts'
import { synced } from './sync.ts'

const base: ChatData = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))

const cached = (overrides: Parameters<typeof messageDto>[1] = {}) =>
  quotedLoaded(base, messageId(1), toMessage(messageDto(1, { revision_id: messageId(10), ...overrides }), 'saved'))

describe('selectQuote', () => {
  it('selectQuote prefers the loaded message over the cache', () => {
    const loaded = historyLoaded(cached({ content: 'Cached' }), 'C1', { messages: [messageDto(1, { content: 'Loaded' })], next_before: null }, true)

    const quote = selectQuote(loaded, 'C1', messageId(1))

    expect(quote).toMatchObject({ state: 'loaded', message: { content: 'Loaded' } })
  })

  it('selectQuote is loading when nothing is known and unavailable for missing or failed', () => {
    expect(selectQuote(base, 'C1', messageId(1))).toEqual({ state: 'loading' })
    expect(selectQuote(quotedLoaded(base, messageId(1), 'missing'), 'C1', messageId(1))).toEqual({ state: 'unavailable' })
    expect(selectQuote(quotedLoaded(base, messageId(1), 'failed'), 'C1', messageId(1))).toEqual({ state: 'unavailable' })
  })

  it('selectQuote is unavailable for a cached message of another conversation', () => {
    const other = cached({ conversation_id: 'C2' })

    expect(selectQuote(other, 'C1', messageId(1))).toEqual({ state: 'unavailable' })
  })
})

describe('keeping cached quotes current', () => {
  it('messageUpdated updates a cached quote', () => {
    const state = messageUpdated(cached(), received(1, { isDeleted: true, content: '', revisionId: messageId(11) }))

    expect(state.quoted[messageId(1)]).toMatchObject({ isDeleted: true })
  })

  it('messageUpdated ignores an older revision for a cached quote', () => {
    const state = messageUpdated(cached(), received(1, { content: 'Older', revisionId: messageId(9) }))

    expect(state.quoted[messageId(1)]).toMatchObject({ content: 'Message 1' })
  })

  it('synced updates a cached quote from changed_messages', () => {
    const { state } = synced(cached(), {
      conversations: [
        {
          conversation_id: 'C1',
          status: 'ok',
          changed_messages: [messageDto(1, { content: 'Edited', is_edited: true, revision_id: messageId(12) })],
        },
      ],
    } as Parameters<typeof synced>[1])

    expect(state.quoted[messageId(1)]).toMatchObject({ content: 'Edited' })
  })

  it('reconnecting drops failed quotes and keeps missing ones', () => {
    const state = quotedLoaded(quotedLoaded(base, messageId(1), 'failed'), messageId(2), 'missing')

    const next = connectionChanged(state, 'connected')

    expect(next.quoted).toEqual({ [messageId(2)]: 'missing' })
  })
})

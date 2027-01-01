import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chatApi } from '../api/chatApi.ts'
import { emptyChatData } from '../model.ts'
import { setChatApi } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { historyLoaded } from '../store/reducers/messages.ts'
import { channelDto, messageDto, messageId, seedChat } from '../../test/chatFixtures.ts'
import ReplyQuote from './ReplyQuote.tsx'

function seed() {
  const withChannel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
  const state = historyLoaded(
    withChannel,
    'C1',
    {
      messages: [
        messageDto(1, { sender_id: 'me', content: 'Mine' }),
        messageDto(2, { content: 'Theirs' }),
        messageDto(3, { content: '', is_deleted: true }),
      ],
      next_before: null,
    },
    true,
  )
  seedChat({ channels: state.channels, messages: state.messages })
}

describe('ReplyQuote', () => {
  beforeEach(seed)

  afterEach(() => {
    cleanup()
    setChatApi(chatApi)
  })

  it('shows You and the text for my own message', () => {
    render(<ReplyQuote conversationId="C1" messageId={messageId(1)} />)

    expect(screen.getByText('You')).toBeDefined()
    expect(screen.getByText('Mine')).toBeDefined()
  })

  it('shows the peer name for their message', () => {
    render(<ReplyQuote conversationId="C1" messageId={messageId(2)} />)

    expect(screen.getByText('Test User')).toBeDefined()
    expect(screen.getByText('Theirs')).toBeDefined()
  })

  it('shows Message deleted for a deleted original', () => {
    render(<ReplyQuote conversationId="C1" messageId={messageId(3)} />)

    expect(screen.getByText('Message deleted')).toBeDefined()
  })

  it('fetches an unloaded original and shows Loading… meanwhile', async () => {
    const getMessage = vi.fn().mockResolvedValue(messageDto(9, { content: 'Fetched' }))
    setChatApi({ ...chatApi, getMessage })

    render(<ReplyQuote conversationId="C1" messageId={messageId(9)} />)

    expect(screen.getByText('Loading…')).toBeDefined()
    expect(await screen.findByText('Fetched')).toBeDefined()
    expect(getMessage).toHaveBeenCalledWith(messageId(9))
  })

  it('shows Message unavailable for a 404', async () => {
    setChatApi({ ...chatApi, getMessage: vi.fn().mockResolvedValue(null) })

    render(<ReplyQuote conversationId="C1" messageId={messageId(9)} />)

    expect(await screen.findByText('Message unavailable')).toBeDefined()
  })

  it('is not a button without onClick', () => {
    render(<ReplyQuote conversationId="C1" messageId={messageId(1)} />)

    expect(screen.queryByRole('button', { name: 'Go to replied message' })).toBeNull()
  })
})

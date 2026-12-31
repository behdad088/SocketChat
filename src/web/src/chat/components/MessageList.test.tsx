import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { emptyChatData } from '../model.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { historyLoaded } from '../store/reducers/messages.ts'
import { sendFailed, sendStarted } from '../store/reducers/outbox.ts'
import { channelDto, messageDto, messageId, seedChat } from '../../test/chatFixtures.ts'
import Conversation from './Conversation.tsx'
import MessageList from './MessageList.tsx'

function seed(peerDeleted = false) {
  const withChannel = channelLoaded(
    { ...emptyChatData, me: 'me' },
    channelDto({
      conversation_id: 'C1',
      peer_last_read_message_id: messageId(1),
      peer: { ...channelDto({ conversation_id: 'C1' }).peer, is_deleted: peerDeleted },
    }),
  )
  const state = historyLoaded(
    withChannel,
    'C1',
    {
      messages: [
        messageDto(1, { sender_id: 'me', content: 'Read by the peer' }),
        messageDto(2, { content: 'Edited by the peer', is_edited: true }),
        messageDto(3, { sender_id: 'me', content: 'Not read yet' }),
        messageDto(4, { content: '', is_deleted: true }),
      ],
      next_before: null,
    },
    true,
  )
  seedChat({ channels: state.channels, messages: state.messages })
}

describe('MessageList', () => {
  beforeEach(() => {
    vi.spyOn(document, 'hasFocus').mockReturnValue(false)
  })

  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
  })

  it('renders both sides with ticks, edited and deleted messages', () => {
    seed()
    render(<MessageList conversationId="C1" />)

    expect(screen.getByText('Read by the peer')).toBeDefined()
    expect(screen.getByLabelText('Read')).toBeDefined()
    expect(screen.getByLabelText('Sent')).toBeDefined()
    expect(screen.getByText('edited')).toBeDefined()
    expect(screen.getByText('This message was deleted')).toBeDefined()
  })

  it('shows a rate-limited send with its reason and Retry', () => {
    const withChannel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
    const started = sendStarted(withChannel, {
      correlationId: 'corr-1',
      conversationId: 'C1',
      content: 'Too fast',
      tempId: 'local:corr-1',
      messageId: null,
      startedAt: Date.now(),
    })
    const state = sendFailed(started, 'corr-1', 'rate_limited')
    seedChat({ channels: state.channels, messages: state.messages, outbox: state.outbox })
    render(<MessageList conversationId="C1" />)

    expect(screen.getByText("You're sending messages too fast.", { exact: false })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined()
  })

  it('shows a deleted peer as Deleted user and disables the composer', () => {
    seed(true)
    render(
      <MemoryRouter initialEntries={['/c/C1']}>
        <Routes>
          <Route path="/c/:conversationId" element={<Conversation />} />
        </Routes>
      </MemoryRouter>,
    )

    expect(screen.getByRole('heading', { name: 'Deleted user' })).toBeDefined()
    expect((screen.getByRole('textbox', { name: 'Message' }) as HTMLTextAreaElement).disabled).toBe(true)
  })
})

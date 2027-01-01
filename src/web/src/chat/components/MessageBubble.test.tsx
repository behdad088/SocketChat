import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Message } from '../model.ts'
import { messageId } from '../../test/chatFixtures.ts'
import MessageBubble from './MessageBubble.tsx'

const failed: Message = {
  id: messageId(1),
  conversationId: 'C1',
  senderId: 'me',
  content: 'test',
  repliedTo: null,
  createdAt: '2026-12-30T12:00:00Z',
  revisionId: null,
  isEdited: false,
  isDeleted: false,
  reactions: [],
  call: null,
  status: 'failed',
}

describe('MessageBubble', () => {
  afterEach(cleanup)

  it('an own failed message without a correlation id shows Not sent and no Retry', () => {
    render(<MessageBubble message={failed} own tick="failed" onRetry={vi.fn()} onReply={vi.fn()} onJump={vi.fn()} onError={vi.fn()} highlighted={false} />)

    expect(screen.getByText('Not sent')).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
  })

  it('an own failed message with a correlation id offers Retry', () => {
    render(
      <MessageBubble
        message={{ ...failed, correlationId: 'corr-1' }}
        own
        tick="failed"
        onRetry={vi.fn()}
        onReply={vi.fn()}
        onJump={vi.fn()}
        onError={vi.fn()}
        highlighted={false}
      />,
    )

    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined()
  })
})

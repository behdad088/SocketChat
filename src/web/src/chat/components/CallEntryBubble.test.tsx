import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import type { CallInfo, Message } from '../model.ts'
import { messageId } from '../../test/chatFixtures.ts'
import CallEntryBubble from './CallEntryBubble.tsx'

const entry = (call: CallInfo, senderId: string): Message => ({
  id: messageId(1),
  conversationId: 'C1',
  senderId,
  content: '',
  repliedTo: null,
  createdAt: '2026-12-30T12:00:00Z',
  revisionId: null,
  isEdited: false,
  isDeleted: false,
  reactions: [],
  call,
  status: 'saved',
})

function renderEntry(call: CallInfo, own: boolean) {
  const message = entry(call, own ? 'me' : 'peer-C1')
  render(
    <ol>
      <CallEntryBubble message={message} call={call} own={own} />
    </ol>,
  )
}

describe('CallEntryBubble', () => {
  afterEach(cleanup)

  it('shows a completed call with its duration and time', () => {
    renderEntry({ callId: 'call-1', outcome: 'completed', durationSeconds: 252 }, false)

    expect(screen.getByText('📞 Voice call · 4:12')).toBeDefined()
    expect(document.querySelector('time')?.getAttribute('datetime')).toBe('2026-12-30T12:00:00Z')
  })

  it('shows the callee a missed call in red', () => {
    renderEntry({ callId: 'call-1', outcome: 'missed', durationSeconds: null }, false)

    expect(screen.getByText('📞 Missed voice call').closest('.chat-call-entry--missed')).not.toBeNull()
  })

  it('shows the caller No answer on their own side', () => {
    renderEntry({ callId: 'call-1', outcome: 'missed', durationSeconds: null }, true)

    const text = screen.getByText('📞 No answer')
    expect(text.closest('.chat-call-entry--missed')).toBeNull()
    expect(text.closest('.chat-bubble-row--own')).not.toBeNull()
  })
})

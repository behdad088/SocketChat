import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it } from 'vitest'
import { channelDto } from '../../test/chatFixtures.ts'
import { emptyChatData, type Channel, type LatestCall } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import ChatListRow from './ChatListRow.tsx'

const channel = channelLoaded(
  { ...emptyChatData, me: 'me' },
  channelDto({ conversation_id: 'C1', latest_message_body: 'test' }),
).channels.C1

function renderRow(row: Channel = channel) {
  render(
    <MemoryRouter>
      <ul>
        <ChatListRow channel={row} active={false} now={new Date('2027-01-01T12:00:00Z')} />
      </ul>
    </MemoryRouter>,
  )
}

describe('ChatListRow', () => {
  afterEach(() => {
    cleanup()
    useChatStore.getState().reset()
  })

  it('shows typing… instead of the last message preview', () => {
    useChatStore.setState({ peerTyping: { C1: true } })

    renderRow()

    expect(screen.getByText('typing…')).toBeTruthy()
    expect(screen.queryByText('test')).toBeNull()
  })

  it('shows the last message when the peer is not typing', () => {
    renderRow()

    expect(screen.getByText('test')).toBeTruthy()
    expect(screen.queryByText('typing…')).toBeNull()
  })

  describe('with a call as the latest entry', () => {
    const withCall = (latestCall: LatestCall): Channel => ({ ...channel, latestMessageBody: '', latestCall })

    it('shows a missed call from the peer in red', () => {
      useChatStore.setState({ me: 'me' })

      renderRow(withCall({ callerId: 'peer-C1', outcome: 'missed', durationSeconds: null }))

      expect(screen.getByText('📞 Missed voice call').className).toContain('chat-row-preview--missed')
    })

    it('shows your own unanswered call as No answer', () => {
      useChatStore.setState({ me: 'me' })

      renderRow(withCall({ callerId: 'me', outcome: 'missed', durationSeconds: null }))

      expect(screen.getByText('📞 No answer').className).not.toContain('chat-row-preview--missed')
    })

    it('shows typing… over a call', () => {
      useChatStore.setState({ me: 'me', peerTyping: { C1: true } })

      renderRow(withCall({ callerId: 'peer-C1', outcome: 'missed', durationSeconds: null }))

      expect(screen.getByText('typing…')).toBeTruthy()
      expect(screen.queryByText('📞 Missed voice call')).toBeNull()
    })
  })
})

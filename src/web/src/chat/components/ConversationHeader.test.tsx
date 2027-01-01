import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it } from 'vitest'
import { channelDto } from '../../test/chatFixtures.ts'
import { emptyChatData, type Channel } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import ConversationHeader from './ConversationHeader.tsx'

function onlineChannel(overrides: Partial<Channel['peer']> = {}): Channel {
  const channel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' })).channels.C1
  return { ...channel, peer: { ...channel.peer, isOnline: true, ...overrides } }
}

function renderHeader(channel: Channel) {
  render(
    <MemoryRouter>
      <ConversationHeader channel={channel} />
    </MemoryRouter>,
  )
}

describe('ConversationHeader', () => {
  afterEach(() => {
    cleanup()
    useChatStore.getState().reset()
  })

  it('shows typing… instead of online while the peer types', () => {
    useChatStore.setState({ peerTyping: { C1: true } })

    renderHeader(onlineChannel())

    expect(screen.getByText('typing…')).toBeTruthy()
    expect(screen.queryByText('online')).toBeNull()
  })

  it('shows online again once typing stops', () => {
    useChatStore.setState({ peerTyping: {} })

    renderHeader(onlineChannel())

    expect(screen.getByText('online')).toBeTruthy()
  })

  it('shows nothing for a deleted peer even if typing was set', () => {
    useChatStore.setState({ peerTyping: { C1: true } })

    renderHeader(onlineChannel({ isDeleted: true }))

    expect(screen.queryByText('typing…')).toBeNull()
  })
})

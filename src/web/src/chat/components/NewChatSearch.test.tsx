import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes, useParams } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ChatApiError, chatApi, type ChatApi } from '../api/chatApi.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'
import { channelDto } from '../../test/chatFixtures.ts'
import NewChatSearch from './NewChatSearch.tsx'

function OpenedChat() {
  const { conversationId } = useParams()
  return <p>Opened {conversationId}</p>
}

function renderSearch() {
  render(
    <MemoryRouter initialEntries={['/']}>
      <Routes>
        <Route path="/" element={<NewChatSearch filter="test@test.com" onFilterChange={() => {}} />} />
        <Route path="/c/:conversationId" element={<OpenedChat />} />
      </Routes>
    </MemoryRouter>,
  )
}

function stubApi(overrides: Partial<ChatApi>): ChatApi {
  const api = { ...chatApi, ...overrides }
  setChatApi(api)
  return api
}

describe('NewChatSearch', () => {
  beforeEach(() => {
    useChatStore.getState().reset()
    useChatStore.getState().startSession('me')
  })

  afterEach(() => {
    cleanup()
    setChatApi(chatApi)
  })

  it('offers to start a chat with a full email address', () => {
    renderSearch()

    expect(screen.getByRole('button', { name: 'Start chat with test@test.com' })).toBeDefined()
  })

  it('says when no account has that email', async () => {
    stubApi({ findUserByEmail: vi.fn().mockResolvedValue(null) })
    renderSearch()

    fireEvent.click(screen.getByRole('button', { name: 'Start chat with test@test.com' }))

    expect(await screen.findByText('No SocketChat account with that email')).toBeDefined()
  })

  it('says when the email is the caller\'s own', async () => {
    stubApi({ findUserByEmail: vi.fn().mockResolvedValue({ user_id: 'me', display_name: 'Test', username: 'test' }) })
    renderSearch()

    fireEvent.click(screen.getByRole('button', { name: 'Start chat with test@test.com' }))

    expect(await screen.findByText("That's you")).toBeDefined()
  })

  it('says too many lookups when the lookup is refused', async () => {
    stubApi({ findUserByEmail: vi.fn().mockRejectedValue(new ChatApiError(429)) })
    renderSearch()

    fireEvent.click(screen.getByRole('button', { name: 'Start chat with test@test.com' }))

    expect(await screen.findByText('Too many lookups. Try again in a few minutes.')).toBeDefined()
  })

  it('says too many new chats when starting the chat is refused', async () => {
    stubApi({
      findUserByEmail: vi.fn().mockResolvedValue({ user_id: 'peer', display_name: 'Test User', username: 'test' }),
      startConversation: vi.fn().mockRejectedValue(new ChatApiError(429)),
    })
    renderSearch()

    fireEvent.click(screen.getByRole('button', { name: 'Start chat with test@test.com' }))

    expect(await screen.findByText("You've started a lot of new chats today. Try again later.")).toBeDefined()
  })

  it('starts the conversation and opens it', async () => {
    const api = stubApi({
      findUserByEmail: vi.fn().mockResolvedValue({ user_id: 'peer', display_name: 'Test User', username: 'test' }),
      startConversation: vi.fn().mockResolvedValue('C1'),
      getConversation: vi.fn().mockResolvedValue(channelDto({ conversation_id: 'C1', last_message_id: null })),
    })
    renderSearch()

    fireEvent.click(screen.getByRole('button', { name: 'Start chat with test@test.com' }))

    expect(await screen.findByText('Opened C1')).toBeDefined()
    expect(api.startConversation).toHaveBeenCalledWith('peer')
    expect(useChatStore.getState().channels.C1).toBeDefined()
  })
})

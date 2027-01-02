import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ChatApiError, chatApi } from '../api/chatApi.ts'
import type { ChatHub } from '../api/hubClient.ts'
import { emptyChatData } from '../model.ts'
import { setChatApi, setChatHub } from '../store/chatStore.ts'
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

  it('renders a call entry without options, reactions or a tick', () => {
    const withChannel = channelLoaded(
      { ...emptyChatData, me: 'me' },
      channelDto({ conversation_id: 'C1', peer_last_read_message_id: messageId(2) }),
    )
    const state = historyLoaded(
      withChannel,
      'C1',
      {
        messages: [
          messageDto(1, { content: 'From the peer' }),
          messageDto(2, {
            sender_id: 'me',
            content: '',
            created_at: new Date(Date.now() - 60_000).toISOString(),
            reactions: [{ user_id: 'peer-C1', emoji: '👍', created_at: new Date().toISOString() }],
            kind: 'call',
            call: { call_id: 'call-1', outcome: 'completed', duration_seconds: 252 },
          }),
        ],
        next_before: null,
      },
      true,
    )
    seedChat({ channels: state.channels, messages: state.messages })
    render(<MessageList conversationId="C1" />)

    expect(screen.getByText('📞 Voice call · 4:12')).toBeDefined()
    expect(screen.getAllByRole('button', { name: 'Message options' })).toHaveLength(1)
    expect(screen.queryByLabelText('Read')).toBeNull()
    expect(screen.queryByLabelText('Sent')).toBeNull()
    expect(screen.queryByLabelText('Reactions')).toBeNull()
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
      repliedTo: null,
    })
    const state = sendFailed(started, 'corr-1', 'rate_limited')
    seedChat({ channels: state.channels, messages: state.messages, outbox: state.outbox })
    render(<MessageList conversationId="C1" />)

    expect(screen.getByText("You're sending messages too fast.", { exact: false })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined()
  })

  it('sends a reply to the message picked from its menu', async () => {
    const sendMessage = vi.fn().mockResolvedValue({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })
    const hub = { typing: vi.fn().mockResolvedValue(undefined), sendMessage } as unknown as ChatHub
    setChatHub(hub)
    seed()
    render(
      <MemoryRouter initialEntries={['/c/C1']}>
        <Routes>
          <Route path="/c/:conversationId" element={<Conversation />} />
        </Routes>
      </MemoryRouter>,
    )
    const row = screen.getByText('Edited by the peer').closest('li') as HTMLElement
    fireEvent.click(within(row).getByRole('button', { name: 'Message options' }))
    fireEvent.click(within(row).getByRole('menuitem', { name: 'Reply' }))
    const box = screen.getByRole('textbox', { name: 'Message' })
    fireEvent.change(box, { target: { value: 'Test reply' } })
    fireEvent.keyDown(box, { key: 'Enter' })

    expect(sendMessage).toHaveBeenCalledWith(expect.objectContaining({ content: 'Test reply', repliedTo: messageId(2) }))
    expect(screen.queryByRole('button', { name: 'Cancel reply' })).toBeNull()
    setChatHub(null)
  })

  it('sending a message tells the peer typing stopped', async () => {
    const typing = vi.fn().mockResolvedValue(undefined)
    const sendMessage = vi.fn().mockResolvedValue({ messageId: messageId(7), createdAt: '2026-12-30T12:00:00Z' })
    setChatHub({ typing, sendMessage } as unknown as ChatHub)
    seed()
    render(
      <MemoryRouter initialEntries={['/c/C1']}>
        <Routes>
          <Route path="/c/:conversationId" element={<Conversation />} />
        </Routes>
      </MemoryRouter>,
    )
    const box = screen.getByRole('textbox', { name: 'Message' })
    fireEvent.change(box, { target: { value: 'Test message' } })
    expect(typing).toHaveBeenLastCalledWith({ conversationId: 'C1', isTyping: true })

    fireEvent.keyDown(box, { key: 'Enter' })

    expect(typing).toHaveBeenLastCalledWith({ conversationId: 'C1', isTyping: false })
    setChatHub(null)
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

describe('jumping to a replied message', () => {
  const scrolled: Element[] = []

  function seedReplyTo(target: number) {
    const withChannel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
    const state = historyLoaded(
      withChannel,
      'C1',
      {
        messages: [
          messageDto(300, { content: 'Close original' }),
          messageDto(301, { sender_id: 'me', content: 'The reply', replied_to: messageId(target) }),
        ],
        next_before: messageId(300),
      },
      true,
    )
    seedChat({ channels: state.channels, messages: state.messages })
  }

  function page(numbers: number[], nextBefore: string | null) {
    return { messages: numbers.map((n) => messageDto(n)), next_before: nextBefore }
  }

  function stubApi(getMessages: typeof chatApi.getMessages) {
    setChatApi({ ...chatApi, getMessages, getMessage: vi.fn().mockResolvedValue(messageDto(50)) })
  }

  function pendingPage() {
    let resolve!: (value: ReturnType<typeof page>) => void
    let reject!: (reason: Error) => void
    const promise = new Promise<ReturnType<typeof page>>((done, fail) => {
      resolve = done
      reject = fail
    })
    return { promise, resolve, reject }
  }

  const row = (n: number) => document.querySelector(`[data-message-id="${messageId(n)}"]`)
  const jump = () => fireEvent.click(screen.getByRole('button', { name: 'Go to replied message' }))

  beforeEach(() => {
    vi.spyOn(document, 'hasFocus').mockReturnValue(false)
    scrolled.length = 0
    Element.prototype.scrollIntoView = vi.fn(function (this: Element) {
      scrolled.push(this)
    })
  })

  afterEach(() => {
    cleanup()
    vi.useRealTimers()
    vi.restoreAllMocks()
    setChatApi(chatApi)
  })

  it('clicking a quote of a loaded message scrolls to it and highlights it', async () => {
    vi.useFakeTimers()
    stubApi(vi.fn())
    seedReplyTo(300)
    render(<MessageList conversationId="C1" />)

    await act(async () => jump())

    expect(scrolled).toEqual([row(300)])
    expect(Element.prototype.scrollIntoView).toHaveBeenCalledWith({ block: 'center' })
    expect(row(300)?.classList.contains('chat-bubble-row--highlight')).toBe(true)
    act(() => vi.advanceTimersByTime(1500))
    expect(row(300)?.classList.contains('chat-bubble-row--highlight')).toBe(false)
  })

  it('shows Finding message… while paging and scrolls when found', async () => {
    const pending = pendingPage()
    stubApi(vi.fn().mockReturnValueOnce(pending.promise))
    seedReplyTo(50)
    render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()
    expect(await screen.findByText('Finding message…')).toBeDefined()
    await act(async () => pending.resolve(page([50], messageId(50))))

    expect(scrolled).toEqual([row(50)])
    expect(screen.queryByText('Finding message…')).toBeNull()
  })

  it('Cancel stops the jump', async () => {
    const pending = pendingPage()
    const getMessages = vi.fn().mockReturnValueOnce(pending.promise)
    stubApi(getMessages)
    seedReplyTo(50)
    render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel' }))
    await act(async () => pending.resolve(page([250], messageId(250))))

    expect(getMessages).toHaveBeenCalledTimes(1)
    expect(screen.queryByText('Finding message…')).toBeNull()
    expect(scrolled).toEqual([])
  })

  it('unmounting stops the jump', async () => {
    const pending = pendingPage()
    const getMessages = vi.fn().mockReturnValueOnce(pending.promise)
    stubApi(getMessages)
    seedReplyTo(50)
    const { unmount } = render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()
    unmount()
    await act(async () => pending.resolve(page([250], messageId(250))))

    expect(getMessages).toHaveBeenCalledTimes(1)
  })

  it('toasts when the original is not in the history', async () => {
    stubApi(vi.fn().mockResolvedValue(page([250], null)))
    seedReplyTo(50)
    render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()

    expect((await screen.findByRole('alert')).textContent).toBe("Original message isn't available")
    expect(scrolled).toEqual([])
  })

  it('the finding bar sits outside the scroller', async () => {
    const pending = pendingPage()
    stubApi(vi.fn().mockReturnValueOnce(pending.promise))
    seedReplyTo(50)
    const { container } = render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()

    const bar = await screen.findByRole('status')
    expect(bar.closest('.chat-messages')).toBeNull()
    expect(container.contains(bar)).toBe(true)
    await act(async () => pending.resolve(page([50], messageId(50))))
  })

  it('a failed jump page shows one error', async () => {
    const pending = pendingPage()
    stubApi(vi.fn().mockReturnValueOnce(pending.promise))
    seedReplyTo(50)
    const { container } = render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')
    jump()
    await screen.findByRole('status')

    fireEvent.scroll(container.querySelector('.chat-messages') as HTMLElement)
    await act(async () => pending.reject(new ChatApiError(500)))

    expect(screen.getAllByRole('alert')).toHaveLength(1)
  })

  it('toasts when a page fails', async () => {
    stubApi(vi.fn().mockRejectedValue(new ChatApiError(429)))
    seedReplyTo(50)
    render(<MessageList conversationId="C1" />)
    await screen.findByText('Message 50')

    jump()

    expect((await screen.findByRole('alert')).textContent).toBe("Couldn't load the original message")
  })
})

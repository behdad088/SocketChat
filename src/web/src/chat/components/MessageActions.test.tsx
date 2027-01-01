import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { ChatHub } from '../api/hubClient.ts'
import type { Message } from '../model.ts'
import { setChatHub } from '../store/chatStore.ts'
import { callHubMethods, messageId, seedChat } from '../../test/chatFixtures.ts'
import MessageActions from './MessageActions.tsx'

vi.mock('./EmojiPanel.tsx', () => ({
  default: ({ onPick }: { onPick(emoji: string): void }) => (
    <button type="button" onClick={() => onPick('🔥')}>
      🔥
    </button>
  ),
}))

const now = Date.now()

function message(overrides: Partial<Message> = {}): Message {
  return {
    id: messageId(1),
    conversationId: 'C1',
    senderId: 'me',
    content: 'Hello',
    repliedTo: null,
    createdAt: new Date(now - 60_000).toISOString(),
    revisionId: null,
    isEdited: false,
    isDeleted: false,
    reactions: [],
    call: null,
    status: 'saved',
    ...overrides,
  }
}

function fakeHub(): ChatHub {
  return {
    ...callHubMethods(),
    start: vi.fn(),
    stop: vi.fn(),
    sendMessage: vi.fn(),
    editMessage: vi.fn().mockResolvedValue(undefined),
    deleteMessage: vi.fn().mockResolvedValue(undefined),
    setReaction: vi.fn().mockResolvedValue(undefined),
    removeReaction: vi.fn().mockResolvedValue(undefined),
    typing: vi.fn().mockResolvedValue(undefined),
  }
}

function renderActions(
  target: Message,
  onOpenChange: (open: boolean) => void = () => {},
  onReply: () => void = () => {},
) {
  render(
    <MessageActions
      message={target}
      open
      onOpenChange={onOpenChange}
      onEdit={vi.fn()}
      onReply={onReply}
      onError={vi.fn()}
    />,
  )
}

describe('MessageActions', () => {
  let hub: ChatHub

  beforeEach(() => {
    seedChat()
    hub = fakeHub()
    setChatHub(hub)
  })

  afterEach(() => {
    cleanup()
    setChatHub(null)
    vi.restoreAllMocks()
  })

  it('offers Reply and reports it', () => {
    const onOpenChange = vi.fn()
    const onReply = vi.fn()
    renderActions(message({ senderId: 'peer-C1' }), onOpenChange, onReply)

    fireEvent.click(screen.getByRole('menuitem', { name: 'Reply' }))

    expect(onReply).toHaveBeenCalled()
    expect(onOpenChange).toHaveBeenCalledWith(false)
  })

  it('offers edit, delete and reactions on your own recent message', () => {
    renderActions(message())

    expect(screen.getByRole('menuitem', { name: 'Edit' })).toBeDefined()
    expect(screen.getByRole('menuitem', { name: 'Delete' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'React with 👍' })).toBeDefined()
  })

  it('offers only reactions on a peer\'s message', () => {
    renderActions(message({ senderId: 'peer-C1' }))

    expect(screen.queryByRole('menuitem', { name: 'Edit' })).toBeNull()
    expect(screen.queryByRole('menuitem', { name: 'Delete' })).toBeNull()
    expect(screen.getByRole('button', { name: 'React with 👍' })).toBeDefined()
  })

  it('removes your reaction when you pick it again', () => {
    renderActions(message({ reactions: [{ userId: 'me', emoji: '❤️' }] }))

    fireEvent.click(screen.getByRole('button', { name: 'React with ❤️' }))

    expect(hub.removeReaction).toHaveBeenCalledWith({ conversationId: 'C1', messageId: messageId(1) })
    expect(hub.setReaction).not.toHaveBeenCalled()
  })

  it('sets a different reaction', () => {
    renderActions(message({ reactions: [{ userId: 'me', emoji: '❤️' }] }))

    fireEvent.click(screen.getByRole('button', { name: 'React with 😂' }))

    expect(hub.setReaction).toHaveBeenCalledWith({ conversationId: 'C1', messageId: messageId(1), emoji: '😂' })
  })

  it('asks before deleting', () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    renderActions(message())

    fireEvent.click(screen.getByRole('menuitem', { name: 'Delete' }))
    expect(confirm).toHaveBeenCalled()
    expect(hub.deleteMessage).not.toHaveBeenCalled()

    confirm.mockReturnValue(true)
    fireEvent.click(screen.getByRole('menuitem', { name: 'Delete' }))
    expect(hub.deleteMessage).toHaveBeenCalledWith({ conversationId: 'C1', messageId: messageId(1) })
  })

  it('sets a reaction picked from the full picker and closes the menu', async () => {
    const onOpenChange = vi.fn()
    renderActions(message({ senderId: 'peer-C1' }), onOpenChange)

    fireEvent.click(screen.getByRole('button', { name: 'More reactions' }))
    fireEvent.click(await screen.findByRole('button', { name: '🔥' }))

    expect(hub.setReaction).toHaveBeenCalledWith({ conversationId: 'C1', messageId: messageId(1), emoji: '🔥' })
    expect(onOpenChange).toHaveBeenCalledWith(false)
  })

  it('closes the full picker when More reactions is pressed again', async () => {
    renderActions(message())
    const more = screen.getByRole('button', { name: 'More reactions' })

    fireEvent.click(more)
    await screen.findByRole('dialog', { name: 'Choose a reaction' })
    fireEvent.click(more)

    expect(screen.queryByRole('dialog', { name: 'Choose a reaction' })).toBeNull()
    expect(more.getAttribute('aria-expanded')).toBe('false')
  })

  it('shows your reaction from the full picker beside the quick ones, so you can remove it', () => {
    renderActions(message({ reactions: [{ userId: 'me', emoji: '🔥' }] }))

    const custom = screen.getByRole('button', { name: 'React with 🔥' })
    expect(custom.getAttribute('aria-pressed')).toBe('true')

    fireEvent.click(custom)

    expect(hub.removeReaction).toHaveBeenCalledWith({ conversationId: 'C1', messageId: messageId(1) })
  })
})

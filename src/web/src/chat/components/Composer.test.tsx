import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { emptyChatData } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { historyLoaded } from '../store/reducers/messages.ts'
import { channelDto, messageDto, messageId, received, seedChat } from '../../test/chatFixtures.ts'
import Composer, { MAX_MESSAGE_LENGTH } from './Composer.tsx'

vi.mock('./EmojiPanel.tsx', () => ({
  default: ({ onPick }: { onPick(emoji: string): void }) => (
    <button type="button" onClick={() => onPick('😀')}>
      😀
    </button>
  ),
}))

const input = () => screen.getByRole('textbox', { name: 'Message' }) as HTMLTextAreaElement
const sendButton = () => screen.getByRole('button', { name: 'Send' }) as HTMLButtonElement
const emojiButton = () => screen.getByRole('button', { name: 'Emoji' }) as HTMLButtonElement

async function pickEmoji() {
  fireEvent.click(await screen.findByRole('button', { name: '😀' }))
}

describe('Composer', () => {
  afterEach(cleanup)

  it('sends on Enter and clears', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'hello' } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(onSend).toHaveBeenCalledWith('hello')
    expect(input().value).toBe('')
  })

  it('does not send on Shift+Enter', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'hello' } })
    const event = fireEvent.keyDown(input(), { key: 'Enter', shiftKey: true })

    expect(onSend).not.toHaveBeenCalled()
    expect(event).toBe(true)
  })

  it('does not send whitespace', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: '   \n ' } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(onSend).not.toHaveBeenCalled()
    expect(sendButton().disabled).toBe(true)
  })

  it('disables Send over 4000 characters', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'a'.repeat(MAX_MESSAGE_LENGTH + 1) } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(sendButton().disabled).toBe(true)
    expect(onSend).not.toHaveBeenCalled()
  })

  it('accepts exactly 4000 characters', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'a'.repeat(MAX_MESSAGE_LENGTH) } })

    expect(sendButton().disabled).toBe(false)
  })

  it('disables the input when disabled', () => {
    render(<Composer onSend={vi.fn()} disabled />)

    expect(input().disabled).toBe(true)
  })

  it('inserts a picked emoji at the cursor', async () => {
    render(<Composer onSend={vi.fn()} disabled={false} />)
    fireEvent.change(input(), { target: { value: 'testtest' } })
    input().setSelectionRange(4, 4)

    fireEvent.click(emojiButton())
    await pickEmoji()

    expect(input().value).toBe('test😀test')
    expect(input().selectionStart).toBe(6)
  })

  it('replaces the selected text with a picked emoji', async () => {
    render(<Composer onSend={vi.fn()} disabled={false} />)
    fireEvent.change(input(), { target: { value: 'testtest' } })
    input().setSelectionRange(0, 4)

    fireEvent.click(emojiButton())
    await pickEmoji()

    expect(input().value).toBe('😀test')
  })

  it('keeps the picker open for another emoji', async () => {
    render(<Composer onSend={vi.fn()} disabled={false} />)

    fireEvent.click(emojiButton())
    await pickEmoji()
    await pickEmoji()

    expect(input().value).toBe('😀😀')
  })

  it('closes the picker on Escape', async () => {
    render(<Composer onSend={vi.fn()} disabled={false} />)
    fireEvent.click(emojiButton())
    await screen.findByRole('button', { name: '😀' })

    fireEvent.keyDown(document, { key: 'Escape' })

    expect(screen.queryByRole('dialog', { name: 'Choose an emoji' })).toBeNull()
    expect(emojiButton().getAttribute('aria-expanded')).toBe('false')
  })

  it('disables the emoji button when disabled', () => {
    render(<Composer onSend={vi.fn()} disabled />)

    expect(emojiButton().disabled).toBe(true)
  })

  it('reports text changes', () => {
    const onTextChange = vi.fn()
    render(<Composer onSend={vi.fn()} onTextChange={onTextChange} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'hi' } })

    expect(onTextChange).toHaveBeenLastCalledWith('hi')
  })

  it('reports an empty text after sending', () => {
    const onTextChange = vi.fn()
    render(<Composer onSend={vi.fn()} onTextChange={onTextChange} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'hi' } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(onTextChange).toHaveBeenLastCalledWith('')
  })

  it('does not report a change when the send is refused', () => {
    const onTextChange = vi.fn()
    render(<Composer onSend={vi.fn()} onTextChange={onTextChange} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'a'.repeat(MAX_MESSAGE_LENGTH + 1) } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(onTextChange).not.toHaveBeenCalledWith('')
  })

  describe('replying', () => {
    const target = () => {
      const withChannel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
      const state = historyLoaded(withChannel, 'C1', { messages: [messageDto(2, { content: 'Theirs' })], next_before: null }, true)
      seedChat({ channels: state.channels, messages: state.messages })
      return state.messages.C1.byId[messageId(2)]
    }

    it('shows the reply bar and cancels it with the button', () => {
      const onCancelReply = vi.fn()
      render(<Composer onSend={vi.fn()} replyTo={target()} onCancelReply={onCancelReply} disabled={false} />)

      expect(screen.getByText('Theirs')).toBeDefined()
      fireEvent.click(screen.getByRole('button', { name: 'Cancel reply' }))

      expect(onCancelReply).toHaveBeenCalled()
    })

    it('cancels the reply with Escape', () => {
      const onCancelReply = vi.fn()
      render(<Composer onSend={vi.fn()} replyTo={target()} onCancelReply={onCancelReply} disabled={false} />)

      fireEvent.keyDown(input(), { key: 'Escape' })

      expect(onCancelReply).toHaveBeenCalled()
    })

    it('Escape with the picker open closes only the picker', async () => {
      const onCancelReply = vi.fn()
      render(<Composer onSend={vi.fn()} replyTo={target()} onCancelReply={onCancelReply} disabled={false} />)
      fireEvent.click(emojiButton())
      await pickEmoji()

      fireEvent.keyDown(input(), { key: 'Escape' })

      expect(screen.queryByRole('button', { name: '😀' })).toBeNull()
      expect(onCancelReply).not.toHaveBeenCalled()
    })

    it('picking a message to reply to focuses the input', () => {
      const { rerender } = render(<Composer onSend={vi.fn()} onCancelReply={vi.fn()} disabled={false} />)

      rerender(<Composer onSend={vi.fn()} replyTo={target()} onCancelReply={vi.fn()} disabled={false} />)

      expect(document.activeElement).toBe(input())
    })

    it('the reply bar follows a deleted target', async () => {
      render(<Composer onSend={vi.fn()} replyTo={target()} onCancelReply={vi.fn()} disabled={false} />)

      act(() =>
        useChatStore.getState().applyUpdate(received(2, { content: '', isDeleted: true, revisionId: messageId(20) })),
      )

      expect(await screen.findByText('Message deleted')).toBeDefined()
    })
  })

  it('reports an inserted emoji as a text change', async () => {
    const onTextChange = vi.fn()
    render(<Composer onSend={vi.fn()} onTextChange={onTextChange} disabled={false} />)

    fireEvent.click(emojiButton())
    await pickEmoji()

    expect(onTextChange).toHaveBeenLastCalledWith('😀')
  })
})

import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import Composer from './Composer.tsx'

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

    fireEvent.change(input(), { target: { value: 'a'.repeat(4001) } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(sendButton().disabled).toBe(true)
    expect(onSend).not.toHaveBeenCalled()
  })

  it('accepts exactly 4000 characters', () => {
    const onSend = vi.fn()
    render(<Composer onSend={onSend} disabled={false} />)

    fireEvent.change(input(), { target: { value: 'a'.repeat(4000) } })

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

    fireEvent.change(input(), { target: { value: 'a'.repeat(4001) } })
    fireEvent.keyDown(input(), { key: 'Enter' })

    expect(onTextChange).not.toHaveBeenCalledWith('')
  })

  it('reports an inserted emoji as a text change', async () => {
    const onTextChange = vi.fn()
    render(<Composer onSend={vi.fn()} onTextChange={onTextChange} disabled={false} />)

    fireEvent.click(emojiButton())
    await pickEmoji()

    expect(onTextChange).toHaveBeenLastCalledWith('😀')
  })
})

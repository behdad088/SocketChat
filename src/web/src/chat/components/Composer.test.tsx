import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import Composer from './Composer.tsx'

const input = () => screen.getByRole('textbox', { name: 'Message' }) as HTMLTextAreaElement
const sendButton = () => screen.getByRole('button', { name: 'Send' }) as HTMLButtonElement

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
})

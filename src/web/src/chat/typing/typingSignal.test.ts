import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createTypingSignal, TYPING_IDLE_MS, TYPING_REPEAT_MS } from './typingSignal.ts'

describe('createTypingSignal', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => vi.useRealTimers())

  it('uses a 3 s repeat and a 5 s idle stop', () => {
    expect(TYPING_REPEAT_MS).toBe(3_000)
    expect(TYPING_IDLE_MS).toBe(5_000)
  })

  it('sends true on the first non-empty input', () => {
    const send = vi.fn()

    createTypingSignal(send).input('h')

    expect(send.mock.calls).toEqual([[true]])
  })

  it('does not repeat within 3 s', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.input('h')
    vi.advanceTimersByTime(TYPING_REPEAT_MS - 1)
    signal.input('he')

    expect(send).toHaveBeenCalledTimes(1)
  })

  it('repeats after 3 s of continued typing', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.input('h')
    vi.advanceTimersByTime(TYPING_REPEAT_MS)
    signal.input('he')

    expect(send.mock.calls).toEqual([[true], [true]])
  })

  it('sends false after 5 s without input', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.input('h')
    vi.advanceTimersByTime(TYPING_IDLE_MS)

    expect(send.mock.calls).toEqual([[true], [false]])
  })

  it('sends false when the text is cleared', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.input('h')
    signal.input('')

    expect(send.mock.calls).toEqual([[true], [false]])
  })

  it('treats whitespace as empty', () => {
    const send = vi.fn()

    createTypingSignal(send).input('  ')

    expect(send).not.toHaveBeenCalled()
  })

  it('stop sends false only while typing', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.stop()
    signal.input('h')
    signal.stop()
    signal.stop()
    vi.advanceTimersByTime(TYPING_IDLE_MS)

    expect(send.mock.calls).toEqual([[true], [false]])
  })

  it('sends true at once when typing resumes after a stop', () => {
    const send = vi.fn()
    const signal = createTypingSignal(send)

    signal.input('h')
    vi.advanceTimersByTime(1_000)
    signal.stop()
    signal.input('x')

    expect(send.mock.calls).toEqual([[true], [false], [true]])
  })
})

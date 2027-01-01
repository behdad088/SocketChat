import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPeerTyping, PEER_TYPING_EXPIRY_MS } from './peerTyping.ts'

describe('createPeerTyping', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => vi.useRealTimers())

  it('expires 8 s after the last start', () => {
    const set = vi.fn()
    const typing = createPeerTyping(set)

    typing.started('C1')
    vi.advanceTimersByTime(PEER_TYPING_EXPIRY_MS - 1)
    expect(set).toHaveBeenCalledTimes(1)
    vi.advanceTimersByTime(1)

    expect(PEER_TYPING_EXPIRY_MS).toBe(8_000)
    expect(set.mock.calls).toEqual([
      ['C1', true],
      ['C1', false],
    ])
  })

  it('restarts the expiry on every start', () => {
    const set = vi.fn()
    const typing = createPeerTyping(set)

    typing.started('C1')
    vi.advanceTimersByTime(6_000)
    typing.started('C1')
    vi.advanceTimersByTime(6_000)

    expect(set).not.toHaveBeenCalledWith('C1', false)
  })

  it('stops at once and cancels the expiry', () => {
    const set = vi.fn()
    const typing = createPeerTyping(set)

    typing.started('C1')
    typing.stopped('C1')
    vi.advanceTimersByTime(PEER_TYPING_EXPIRY_MS)

    expect(set.mock.calls).toEqual([
      ['C1', true],
      ['C1', false],
    ])
  })

  it('clears every conversation', () => {
    const set = vi.fn()
    const typing = createPeerTyping(set)
    typing.started('C1')
    typing.started('C2')
    set.mockClear()

    typing.clearAll()
    vi.advanceTimersByTime(PEER_TYPING_EXPIRY_MS)

    expect(set.mock.calls).toEqual([
      ['C1', false],
      ['C2', false],
    ])
  })

  it('dispose cancels timers without writing', () => {
    const set = vi.fn()
    const typing = createPeerTyping(set)

    typing.started('C1')
    typing.dispose()
    vi.advanceTimersByTime(PEER_TYPING_EXPIRY_MS)

    expect(set.mock.calls).toEqual([['C1', true]])
  })
})

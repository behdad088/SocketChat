import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData } from '../../model.ts'
import { peerTypingChanged, peerTypingCleared } from './typing.ts'

const session: ChatData = { ...emptyChatData, me: 'me' }

describe('peerTypingChanged', () => {
  it('marks a conversation as typing', () => {
    expect(peerTypingChanged(session, 'C1', true).peerTyping).toEqual({ C1: true })
  })

  it('removes a conversation that stops typing', () => {
    const typing = peerTypingChanged(session, 'C1', true)

    expect(peerTypingChanged(typing, 'C1', false).peerTyping).toEqual({})
  })

  it('returns the same state when nothing changes', () => {
    const typing = peerTypingChanged(session, 'C1', true)

    expect(peerTypingChanged(session, 'C1', false)).toBe(session)
    expect(peerTypingChanged(typing, 'C1', true)).toBe(typing)
  })
})

describe('peerTypingCleared', () => {
  it('clears every conversation', () => {
    const typing = peerTypingChanged(peerTypingChanged(session, 'C1', true), 'C2', true)

    expect(peerTypingCleared(typing).peerTyping).toEqual({})
    expect(peerTypingCleared(session)).toBe(session)
  })
})

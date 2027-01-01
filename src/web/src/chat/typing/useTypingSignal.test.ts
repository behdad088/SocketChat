import { renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { useChatStore } from '../store/chatStore.ts'
import { useTypingSignal } from './useTypingSignal.ts'

describe('useTypingSignal', () => {
  afterEach(() => vi.restoreAllMocks())

  it('sends through the store for its conversation', () => {
    const sendTyping = vi.spyOn(useChatStore.getState(), 'sendTyping').mockImplementation(() => {})
    const { result } = renderHook(() => useTypingSignal('C1'))

    result.current.input('h')

    expect(sendTyping).toHaveBeenCalledWith('C1', true)
  })

  it('sends false for the old conversation on unmount', () => {
    const sendTyping = vi.spyOn(useChatStore.getState(), 'sendTyping').mockImplementation(() => {})
    const { result, unmount } = renderHook(() => useTypingSignal('C1'))
    result.current.input('h')

    unmount()

    expect(sendTyping).toHaveBeenLastCalledWith('C1', false)
  })
})

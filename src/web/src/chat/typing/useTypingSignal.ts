import { useEffect, useMemo } from 'react'
import { useChatStore } from '../store/chatStore.ts'
import { createTypingSignal, type TypingSignal } from './typingSignal.ts'

export function useTypingSignal(conversationId: string): TypingSignal {
  const signal = useMemo(
    () => createTypingSignal((isTyping) => useChatStore.getState().sendTyping(conversationId, isTyping)),
    [conversationId],
  )
  useEffect(() => () => signal.stop(), [signal])
  return signal
}

import { useEffect } from 'react'
import { useChatStore } from '../store/chatStore.ts'
import { selectReadTarget } from '../store/selectors.ts'

// Marks the chat read only while someone can actually see its newest message.
export function useMarkRead(conversationId: string, atBottom: boolean): void {
  const target = useChatStore((store) => selectReadTarget(store, conversationId))
  const markRead = useChatStore((store) => store.markRead)

  useEffect(() => {
    if (!target || !atBottom) return
    const check = () => {
      if (document.hasFocus() && document.visibilityState !== 'hidden') markRead(conversationId).catch(() => {})
    }
    check()
    window.addEventListener('focus', check)
    document.addEventListener('visibilitychange', check)
    return () => {
      window.removeEventListener('focus', check)
      document.removeEventListener('visibilitychange', check)
    }
  }, [conversationId, target, atBottom, markRead])
}

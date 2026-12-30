import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useShallow } from 'zustand/react/shallow'
import { useMarkRead } from '../hooks/useMarkRead.ts'
import { useChatStore } from '../store/chatStore.ts'
import { selectMessages, selectTick } from '../store/selectors.ts'
import MessageBubble from './MessageBubble.tsx'

// How close to an edge, in pixels, still counts as being at it.
const EDGE_PX = 48
const TOAST_MS = 4000

function MessageList({ conversationId }: { conversationId: string }) {
  const messages = useChatStore(useShallow((store) => selectMessages(store, conversationId)))
  const channel = useChatStore((store) => store.channels[conversationId])
  const me = useChatStore((store) => store.me)
  const hasOlder = useChatStore((store) => store.messages[conversationId]?.nextBefore != null)
  const loadHistory = useChatStore((store) => store.loadHistory)
  const retry = useChatStore((store) => store.retry)

  const scroller = useRef<HTMLDivElement>(null)
  const stickToBottom = useRef(true)
  const restoreFromBottom = useRef<number | null>(null)
  const [atBottom, setAtBottom] = useState(true)
  const [olderFailed, setOlderFailed] = useState(false)
  const [toast, setToast] = useState<{ text: string; at: number } | null>(null)

  useEffect(() => {
    if (!toast) return
    const timer = window.setTimeout(() => setToast(null), TOAST_MS)
    return () => window.clearTimeout(timer)
  }, [toast])

  useMarkRead(conversationId, atBottom)

  const loadOlder = () => {
    const element = scroller.current
    if (!element || restoreFromBottom.current !== null) return
    restoreFromBottom.current = element.scrollHeight - element.scrollTop
    setOlderFailed(false)
    loadHistory(conversationId, true)
      .catch(() => setOlderFailed(true))
      .finally(() => {
        // Nothing was added if the page came back empty or failed, so there is nothing to restore.
        requestAnimationFrame(() => (restoreFromBottom.current = null))
      })
  }

  const onScroll = () => {
    const element = scroller.current
    if (!element) return
    const bottom = element.scrollHeight - element.scrollTop - element.clientHeight < EDGE_PX
    stickToBottom.current = bottom
    setAtBottom(bottom)
    if (element.scrollTop < EDGE_PX && hasOlder && !olderFailed) loadOlder()
  }

  const newest = messages.at(-1)
  useLayoutEffect(() => {
    const element = scroller.current
    if (!element) return
    if (restoreFromBottom.current !== null) {
      element.scrollTop = element.scrollHeight - restoreFromBottom.current
      restoreFromBottom.current = null
    } else if (stickToBottom.current || newest?.senderId === me) {
      element.scrollTop = element.scrollHeight
    }
  }, [messages, newest, me])

  return (
    <div className="chat-messages" ref={scroller} onScroll={onScroll}>
      {olderFailed && (
        <p className="chat-list-note" role="alert">
          Couldn't load older messages.{' '}
          <button type="button" className="chat-link-button" onClick={loadOlder}>
            Retry
          </button>
        </p>
      )}
      <ol className="chat-message-list">
        {messages.map((message) => (
          <MessageBubble
            key={message.id}
            message={message}
            own={message.senderId === me}
            tick={selectTick(message, channel)}
            onRetry={(correlationId) => void retry(correlationId)}
            onError={(text) => setToast({ text, at: Date.now() })}
          />
        ))}
      </ol>
      {toast && (
        <p className="chat-toast" role="alert">
          {toast.text}
        </p>
      )}
    </div>
  )
}

export default MessageList

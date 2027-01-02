import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useShallow } from 'zustand/react/shallow'
import { useMarkRead } from '../hooks/useMarkRead.ts'
import { nextScrollTop, type ListSnapshot } from '../scroll.ts'
import type { Message } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { selectMessages, selectTick } from '../store/selectors.ts'
import CallEntryBubble from './CallEntryBubble.tsx'
import MessageBubble from './MessageBubble.tsx'

// How close to an edge, in pixels, still counts as being at it.
const EDGE_PX = 48
const TOAST_MS = 4000
const HIGHLIGHT_MS = 1500

interface MessageListProps {
  conversationId: string
  onReply?(message: Message): void
}

function MessageList({ conversationId, onReply = () => {} }: MessageListProps) {
  const messages = useChatStore(useShallow((store) => selectMessages(store, conversationId)))
  const channel = useChatStore((store) => store.channels[conversationId])
  const me = useChatStore((store) => store.me)
  const hasOlder = useChatStore((store) => store.messages[conversationId]?.nextBefore != null)
  const loadHistory = useChatStore((store) => store.loadHistory)
  const retry = useChatStore((store) => store.retry)
  const findMessage = useChatStore((store) => store.findMessage)

  const scroller = useRef<HTMLDivElement>(null)
  const stickToBottom = useRef(true)
  const previous = useRef<ListSnapshot | null>(null)
  const [atBottom, setAtBottom] = useState(true)
  const [olderFailed, setOlderFailed] = useState(false)
  const [toast, setToast] = useState<{ text: string; at: number } | null>(null)
  const jump = useRef<AbortController | null>(null)
  const [finding, setFinding] = useState(false)
  const [highlight, setHighlight] = useState<{ id: string; at: number } | null>(null)

  useEffect(() => () => jump.current?.abort(), [])

  useEffect(() => {
    if (!highlight) return
    const timer = window.setTimeout(() => setHighlight(null), HIGHLIGHT_MS)
    return () => window.clearTimeout(timer)
  }, [highlight])

  useEffect(() => {
    if (!toast) return
    const timer = window.setTimeout(() => setToast(null), TOAST_MS)
    return () => window.clearTimeout(timer)
  }, [toast])

  useMarkRead(conversationId, atBottom)

  const loadOlder = () => {
    setOlderFailed(false)
    loadHistory(conversationId, true).catch(() => setOlderFailed(true))
  }

  const cancelJump = () => {
    jump.current?.abort()
    jump.current = null
    setFinding(false)
  }

  const jumpTo = async (messageId: string) => {
    cancelJump()
    const controller = new AbortController()
    jump.current = controller
    if (!useChatStore.getState().messages[conversationId]?.byId[messageId]) setFinding(true)
    const result = await findMessage(conversationId, messageId, controller.signal)
    if (controller.signal.aborted) return
    jump.current = null
    setFinding(false)
    if (result === 'found') setHighlight({ id: messageId, at: Date.now() })
    else if (result === 'missing') setToast({ text: "Original message isn't available", at: Date.now() })
    else if (result === 'failed') setToast({ text: "Couldn't load the original message", at: Date.now() })
  }

  const onScroll = () => {
    const element = scroller.current
    if (!element) return
    const bottom = element.scrollHeight - element.scrollTop - element.clientHeight < EDGE_PX
    stickToBottom.current = bottom
    setAtBottom(bottom)
    if (element.scrollTop < EDGE_PX && hasOlder && !olderFailed && !jump.current) loadOlder()
  }

  useLayoutEffect(() => {
    const element = scroller.current
    if (!element) return
    const newest = messages.at(-1)
    const next: ListSnapshot = {
      firstId: messages[0]?.id ?? null,
      lastId: newest?.id ?? null,
      lastFromMe: newest?.senderId === me,
      scrollHeight: element.scrollHeight,
    }
    const top = nextScrollTop(previous.current, next, element.scrollTop, stickToBottom.current)
    if (top !== null) element.scrollTop = top
    previous.current = next
  }, [messages, me])

  // Runs after the effect above, so a page the jump loaded keeps the reader's place before the row is scrolled to.
  useLayoutEffect(() => {
    if (!highlight) return
    scroller.current?.querySelector(`[data-message-id="${highlight.id}"]`)?.scrollIntoView({ block: 'center' })
  }, [highlight])

  return (
    <div className="chat-messages-pane">
      {finding && (
        <p className="chat-find-bar" role="status">
          Finding message…{' '}
          <button type="button" className="chat-link-button" onClick={cancelJump}>
            Cancel
          </button>
        </p>
      )}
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
          {messages.map((message) =>
            message.call ? (
              <CallEntryBubble key={message.id} message={message} call={message.call} own={message.senderId === me} />
            ) : (
              <MessageBubble
                key={message.id}
                message={message}
                own={message.senderId === me}
                tick={selectTick(message, channel)}
                onRetry={(correlationId) => void retry(correlationId)}
                onReply={onReply}
                onJump={(messageId) => void jumpTo(messageId)}
                onError={(text) => setToast({ text, at: Date.now() })}
                highlighted={highlight?.id === message.id}
              />
            ),
          )}
        </ol>
        {toast && (
          <p className="chat-toast" role="alert">
            {toast.text}
          </p>
        )}
      </div>
    </div>
  )
}

export default MessageList

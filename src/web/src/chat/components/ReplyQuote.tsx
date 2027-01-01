import { useEffect } from 'react'
import { useShallow } from 'zustand/react/shallow'
import { useChatStore } from '../store/chatStore.ts'
import { selectQuote } from '../store/selectors.ts'

interface ReplyQuoteProps {
  conversationId: string
  messageId: string
  onClick?(): void
}

function ReplyQuote({ conversationId, messageId, onClick }: ReplyQuoteProps) {
  const quote = useChatStore(useShallow((store) => selectQuote(store, conversationId, messageId)))
  const me = useChatStore((store) => store.me)
  const peerName = useChatStore((store) => store.channels[conversationId]?.peer.displayName ?? '')
  const loadQuoted = useChatStore((store) => store.loadQuoted)

  useEffect(() => {
    if (quote.state === 'loading') void loadQuoted(messageId)
  }, [quote.state, messageId, loadQuoted])

  let sender: string | null = null
  let text: string
  if (quote.state === 'loading') text = 'Loading…'
  else if (quote.state === 'unavailable') text = 'Message unavailable'
  else {
    sender = quote.message.senderId === me ? 'You' : peerName
    text = quote.message.isDeleted ? 'Message deleted' : quote.message.content.split('\n')[0]
  }

  const body = (
    <>
      {sender && <span className="chat-reply-quote-sender">{sender}</span>}
      <span className="chat-reply-quote-text">{text}</span>
    </>
  )
  return onClick ? (
    <button type="button" className="chat-reply-quote" aria-label="Go to replied message" onClick={onClick}>
      {body}
    </button>
  ) : (
    <div className="chat-reply-quote">{body}</div>
  )
}

export default ReplyQuote

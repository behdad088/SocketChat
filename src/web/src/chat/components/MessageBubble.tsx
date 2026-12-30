import { formatTime } from '../format.ts'
import type { Message } from '../model.ts'
import type { Tick } from '../store/selectors.ts'

const REJECTION_TEXT: Record<string, string> = {
  not_allowed: 'you can’t message this person',
  not_found: 'this chat no longer exists',
  invalid: 'the message isn’t valid',
}

const TICKS: Record<Exclude<Tick, 'failed' | 'rejected'>, { label: string; symbol: string }> = {
  clock: { label: 'Sending', symbol: '🕓' },
  sent: { label: 'Sent', symbol: '✓' },
  read: { label: 'Read', symbol: '✓✓' },
}

interface MessageBubbleProps {
  message: Message
  own: boolean
  tick: Tick
  onRetry(correlationId: string): void
}

function MessageBubble({ message, own, tick, onRetry }: MessageBubbleProps) {
  const correlationId = message.correlationId
  return (
    <li className={`chat-bubble-row${own ? ' chat-bubble-row--own' : ''}`}>
      <div className={`chat-bubble${own ? ' chat-bubble--own' : ''}${message.isDeleted ? ' chat-bubble--deleted' : ''}`}>
        <p className="chat-bubble-text">{message.isDeleted ? 'This message was deleted' : message.content}</p>
        <span className="chat-bubble-meta">
          {message.isEdited && !message.isDeleted && <span>edited</span>}
          <time dateTime={message.createdAt}>{formatTime(message.createdAt)}</time>
          {own && tick in TICKS && (
            <span className={`chat-tick chat-tick--${tick}`} aria-label={TICKS[tick as keyof typeof TICKS].label}>
              {TICKS[tick as keyof typeof TICKS].symbol}
            </span>
          )}
        </span>
      </div>
      {own && tick === 'failed' && correlationId && (
        <p className="chat-bubble-failure">
          Not sent ·{' '}
          <button type="button" className="chat-link-button" onClick={() => onRetry(correlationId)}>
            Retry
          </button>
        </p>
      )}
      {own && tick === 'rejected' && (
        <p className="chat-bubble-failure">
          Not sent{message.failureReason ? `: ${REJECTION_TEXT[message.failureReason] ?? message.failureReason}` : ''}
        </p>
      )}
    </li>
  )
}

export default MessageBubble

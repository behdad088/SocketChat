import { useCallback, useRef, useState, type PointerEvent } from 'react'
import { hubErrorCode, hubErrorText } from '../api/hubClient.ts'
import { formatTime } from '../format.ts'
import type { Message, Reaction } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { DELETED_TEXT } from '../store/reducers/messages.ts'
import type { Tick } from '../store/selectors.ts'
import EditMessage from './EditMessage.tsx'
import MessageActions from './MessageActions.tsx'
import ReplyQuote from './ReplyQuote.tsx'
import { useDismiss } from './useDismiss.ts'

const LONG_PRESS_MS = 500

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

function reactionCounts(reactions: Reaction[], me: string | null) {
  const counts = new Map<string, { count: number; mine: boolean }>()
  for (const { emoji, userId } of reactions) {
    const entry = counts.get(emoji) ?? { count: 0, mine: false }
    counts.set(emoji, { count: entry.count + 1, mine: entry.mine || userId === me })
  }
  return [...counts]
}

interface MessageBubbleProps {
  message: Message
  own: boolean
  tick: Tick
  onRetry(correlationId: string): void
  onReply(message: Message): void
  onJump(messageId: string): void
  onError(text: string): void
  highlighted: boolean
}

function MessageBubble({ message, own, tick, onRetry, onReply, onJump, onError, highlighted }: MessageBubbleProps) {
  const me = useChatStore((store) => store.me)
  const edit = useChatStore((store) => store.edit)
  const [menuOpen, setMenuOpen] = useState(false)
  const [editing, setEditing] = useState(false)
  const rowRef = useRef<HTMLLIElement>(null)
  const pressTimer = useRef<number | null>(null)
  useDismiss(menuOpen, rowRef, useCallback(() => setMenuOpen(false), []))

  const cancelPress = () => {
    if (pressTimer.current !== null) window.clearTimeout(pressTimer.current)
    pressTimer.current = null
  }
  const startPress = (event: PointerEvent) => {
    cancelPress()
    if (event.pointerType !== 'touch') return
    pressTimer.current = window.setTimeout(() => setMenuOpen(true), LONG_PRESS_MS)
  }

  const save = (content: string) => {
    setEditing(false)
    edit(message, content).catch((error: unknown) => onError(hubErrorText(hubErrorCode(error))))
  }

  const correlationId = message.correlationId
  const repliedTo = message.repliedTo
  const tickInfo = own && tick in TICKS ? TICKS[tick as keyof typeof TICKS] : null
  const reactions = message.isDeleted ? [] : reactionCounts(message.reactions, me)

  return (
    <li
      ref={rowRef}
      data-message-id={message.id}
      className={`chat-bubble-row${own ? ' chat-bubble-row--own' : ''}${menuOpen ? ' chat-bubble-row--menu' : ''}${highlighted ? ' chat-bubble-row--highlight' : ''}`}
    >
      <div className="chat-bubble-line">
        <div
          className={`chat-bubble${own ? ' chat-bubble--own' : ''}${message.isDeleted ? ' chat-bubble--deleted' : ''}`}
          onPointerDown={startPress}
          onPointerUp={cancelPress}
          onPointerLeave={cancelPress}
          onPointerCancel={cancelPress}
          onContextMenu={(event) => pressTimer.current !== null && event.preventDefault()}
        >
          {repliedTo && !message.isDeleted && (
            <ReplyQuote
              conversationId={message.conversationId}
              messageId={repliedTo}
              onClick={() => onJump(repliedTo)}
            />
          )}
          {editing ? (
            <EditMessage initial={message.content} onSave={save} onCancel={() => setEditing(false)} />
          ) : (
            <p className="chat-bubble-text">{message.isDeleted ? DELETED_TEXT : message.content}</p>
          )}
          <span className="chat-bubble-meta">
            {message.isEdited && !message.isDeleted && <span>edited</span>}
            <time dateTime={message.createdAt}>{formatTime(message.createdAt)}</time>
            {tickInfo && (
              <span className={`chat-tick chat-tick--${tick}`} aria-label={tickInfo.label}>
                {tickInfo.symbol}
              </span>
            )}
          </span>
        </div>
        {!editing && (
          <MessageActions
            message={message}
            open={menuOpen}
            onOpenChange={setMenuOpen}
            onEdit={() => setEditing(true)}
            onReply={() => onReply(message)}
            onError={onError}
          />
        )}
      </div>
      {reactions.length > 0 && (
        <ul className="chat-reactions" aria-label="Reactions">
          {reactions.map(([emoji, { count, mine }]) => (
            <li key={emoji} className={`chat-reaction${mine ? ' chat-reaction--mine' : ''}`}>
              {emoji}
              {count > 1 && <span>{count}</span>}
            </li>
          ))}
        </ul>
      )}
      {/* Only the device that started a send holds its correlation id, so only there can Retry reuse it. */}
      {own && tick === 'failed' && (
        <p className="chat-bubble-failure">
          Not sent
          {correlationId && (
            <>
              {' · '}
              {message.failureReason === 'rate_limited' && <>You're sending messages too fast. ·{' '}</>}
              <button type="button" className="chat-link-button" onClick={() => onRetry(correlationId)}>
                Retry
              </button>
            </>
          )}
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

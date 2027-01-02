import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { flushSync } from 'react-dom'
import type { Message } from '../model.ts'
import EmojiPopover from './EmojiPopover.tsx'
import ReplyQuote from './ReplyQuote.tsx'
import { useDismiss } from './useDismiss.ts'

export const MAX_MESSAGE_LENGTH = 4000

interface ComposerProps {
  onSend(content: string): void
  onTextChange?(text: string): void
  replyTo?: Message | null
  onCancelReply?(): void
  disabled: boolean
}

function Composer({ onSend, onTextChange, replyTo = null, onCancelReply, disabled }: ComposerProps) {
  const [text, setText] = useState('')
  const [pickerOpen, setPickerOpen] = useState(false)
  const formRef = useRef<HTMLFormElement>(null)
  const inputRef = useRef<HTMLTextAreaElement>(null)
  useDismiss(pickerOpen, formRef, useCallback(() => setPickerOpen(false), []))

  const replyId = replyTo?.id
  useEffect(() => {
    if (replyId) inputRef.current?.focus()
  }, [replyId])

  const tooLong = text.length > MAX_MESSAGE_LENGTH
  const canSend = !disabled && !tooLong && text.trim().length > 0

  const send = () => {
    if (!canSend) return
    onSend(text.trim())
    setText('')
    onTextChange?.('')
  }

  const insertEmoji = (emoji: string) => {
    const input = inputRef.current
    if (!input) return
    const { selectionStart: start, selectionEnd: end } = input
    const next = text.slice(0, start) + emoji + text.slice(end)
    flushSync(() => setText(next))
    onTextChange?.(next)
    input.focus()
    input.setSelectionRange(start + emoji.length, start + emoji.length)
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Escape' && pickerOpen) {
      event.preventDefault()
      setPickerOpen(false)
      return
    }
    if (event.key === 'Escape' && replyTo) {
      event.preventDefault()
      onCancelReply?.()
      return
    }
    if (event.key !== 'Enter' || event.shiftKey || event.nativeEvent.isComposing) return
    event.preventDefault()
    send()
  }

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    send()
  }

  return (
    <div className="chat-composer-area">
      {replyTo && (
        <div className="chat-reply-bar">
          <ReplyQuote conversationId={replyTo.conversationId} messageId={replyTo.id} />
          <button type="button" className="chat-icon-button" aria-label="Cancel reply" onClick={onCancelReply}>
            ✕
          </button>
        </div>
      )}
      <form ref={formRef} className="chat-composer" onSubmit={onSubmit}>
        <button
          type="button"
          className="chat-icon-button chat-composer-emoji"
          aria-label="Emoji"
          aria-haspopup="dialog"
          aria-expanded={pickerOpen && !disabled}
          disabled={disabled}
          onClick={() => setPickerOpen(!pickerOpen)}
        >
          😊
        </button>
        {pickerOpen && !disabled && (
          <EmojiPopover label="Choose an emoji" className="chat-composer-emoji-popover" onPick={insertEmoji} />
        )}
        <textarea
          ref={inputRef}
          className="chat-composer-input"
          aria-label="Message"
          placeholder={disabled ? 'You can’t send messages right now' : 'Type a message'}
          rows={1}
          value={text}
          disabled={disabled}
          onChange={(event) => {
            setText(event.target.value)
            onTextChange?.(event.target.value)
          }}
          onKeyDown={onKeyDown}
        />
        {tooLong && (
          <span className="chat-composer-count" role="status">
            {text.length}/{MAX_MESSAGE_LENGTH}
          </span>
        )}
        <button type="submit" className="chat-composer-send" aria-label="Send" disabled={!canSend}>
          ➤
        </button>
      </form>
    </div>
  )
}

export default Composer

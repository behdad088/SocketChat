import { useState, type FormEvent, type KeyboardEvent } from 'react'

export const MAX_MESSAGE_LENGTH = 4000

interface ComposerProps {
  onSend(content: string): void
  disabled: boolean
}

function Composer({ onSend, disabled }: ComposerProps) {
  const [text, setText] = useState('')
  const tooLong = text.length > MAX_MESSAGE_LENGTH
  const canSend = !disabled && !tooLong && text.trim().length > 0

  const send = () => {
    if (!canSend) return
    onSend(text.trim())
    setText('')
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key !== 'Enter' || event.shiftKey || event.nativeEvent.isComposing) return
    event.preventDefault()
    send()
  }

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    send()
  }

  return (
    <form className="chat-composer" onSubmit={onSubmit}>
      <textarea
        className="chat-composer-input"
        aria-label="Message"
        placeholder={disabled ? 'You can’t send messages right now' : 'Type a message'}
        rows={1}
        value={text}
        disabled={disabled}
        onChange={(event) => setText(event.target.value)}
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
  )
}

export default Composer

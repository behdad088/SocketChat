import { useState, type KeyboardEvent } from 'react'
import { MAX_MESSAGE_LENGTH } from './Composer.tsx'

interface EditMessageProps {
  initial: string
  onSave(content: string): void
  onCancel(): void
}

function EditMessage({ initial, onSave, onCancel }: EditMessageProps) {
  const [text, setText] = useState(initial)
  const trimmed = text.trim()
  const valid = trimmed.length > 0 && text.length <= MAX_MESSAGE_LENGTH

  const save = () => {
    if (!valid) return
    if (trimmed === initial) onCancel()
    else onSave(trimmed)
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Escape') {
      event.preventDefault()
      onCancel()
    } else if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault()
      save()
    }
  }

  return (
    <div className="chat-edit">
      <textarea
        className="chat-composer-input"
        aria-label="Edit message"
        value={text}
        autoFocus
        onChange={(event) => setText(event.target.value)}
        onKeyDown={onKeyDown}
      />
      <div className="chat-edit-actions">
        {text.length > MAX_MESSAGE_LENGTH && (
          <span className="chat-composer-count">
            {text.length}/{MAX_MESSAGE_LENGTH}
          </span>
        )}
        <button type="button" className="chat-link-button" onClick={onCancel}>
          Cancel
        </button>
        <button type="button" className="chat-link-button" disabled={!valid} onClick={save}>
          Save
        </button>
      </div>
    </div>
  )
}

export default EditMessage

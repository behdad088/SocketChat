import { hubErrorCode, hubErrorText } from '../api/hubClient.ts'
import type { Message } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { canEditOrDelete } from '../store/reducers/messages.ts'
import ReactionPicker from './ReactionPicker.tsx'

interface MessageActionsProps {
  message: Message
  open: boolean
  onOpenChange(open: boolean): void
  onEdit(): void
  onError(text: string): void
}

function MessageActions({ message, open, onOpenChange, onEdit, onError }: MessageActionsProps) {
  const me = useChatStore((store) => store.me)
  const { react, remove } = useChatStore.getState()
  if (message.status !== 'saved' || message.isDeleted) return null

  const editable = me !== null && canEditOrDelete(message, me, Date.now())
  const mine = message.reactions.find((reaction) => reaction.userId === me)?.emoji ?? null

  const run = (action: () => Promise<void>) => {
    onOpenChange(false)
    action().catch((error: unknown) => onError(hubErrorText(hubErrorCode(error))))
  }

  const confirmDelete = () => {
    if (window.confirm('Delete this message?')) run(() => remove(message))
  }

  return (
    <div className="chat-message-actions">
      <button
        type="button"
        className="chat-icon-button chat-message-actions-button"
        aria-label="Message options"
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => onOpenChange(!open)}
      >
        ⌄
      </button>
      {open && (
        <div className="chat-menu-panel chat-message-actions-panel" role="menu">
          <ReactionPicker selected={mine} onPick={(emoji) => run(() => react(message, emoji))} />
          {editable && (
            <>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  onOpenChange(false)
                  onEdit()
                }}
              >
                Edit
              </button>
              <button type="button" role="menuitem" onClick={confirmDelete}>
                Delete
              </button>
            </>
          )}
        </div>
      )}
    </div>
  )
}

export default MessageActions

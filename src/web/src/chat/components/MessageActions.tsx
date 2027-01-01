import { useState } from 'react'
import { hubErrorCode, hubErrorText } from '../api/hubClient.ts'
import type { Message } from '../model.ts'
import { EMOJI_PANEL_SIZE, placePopover, type Placement } from '../popover.ts'
import { useChatStore } from '../store/chatStore.ts'
import { canEditOrDelete } from '../store/reducers/messages.ts'
import EmojiPopover from './EmojiPopover.tsx'
import ReactionPicker from './ReactionPicker.tsx'

interface MessageActionsProps {
  message: Message
  open: boolean
  onOpenChange(open: boolean): void
  onEdit(): void
  onReply(): void
  onError(text: string): void
}

function MessageActions({ message, open, onOpenChange, onEdit, onReply, onError }: MessageActionsProps) {
  const me = useChatStore((store) => store.me)
  const { react, remove } = useChatStore.getState()
  const [pickerAt, setPickerAt] = useState<Placement | null>(null)
  if (!open && pickerAt) setPickerAt(null)
  if (message.status !== 'saved' || message.isDeleted) return null

  const editable = me !== null && canEditOrDelete(message, me, Date.now())
  const mine = message.reactions.find((reaction) => reaction.userId === me)?.emoji ?? null

  const run = (action: () => Promise<void>) => {
    setPickerAt(null)
    onOpenChange(false)
    action().catch((error: unknown) => onError(hubErrorText(hubErrorCode(error))))
  }

  const pick = (emoji: string) => run(() => react(message, emoji))

  const toggleMore = (anchor: DOMRect) =>
    setPickerAt(
      pickerAt ? null : placePopover(anchor, EMOJI_PANEL_SIZE, { width: window.innerWidth, height: window.innerHeight }),
    )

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
          <ReactionPicker selected={mine} moreOpen={pickerAt !== null} onPick={pick} onMore={toggleMore} />
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              onOpenChange(false)
              onReply()
            }}
          >
            Reply
          </button>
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
      {open && pickerAt && (
        <EmojiPopover label="Choose a reaction" className="chat-reaction-popover" style={pickerAt} onPick={pick} />
      )}
    </div>
  )
}

export default MessageActions

import { REACTIONS } from '../store/reducers/messages.ts'

const QUICK: readonly string[] = REACTIONS

interface ReactionPickerProps {
  selected: string | null
  moreOpen: boolean
  onPick(emoji: string): void
  onMore(anchor: DOMRect): void
}

function ReactionPicker({ selected, moreOpen, onPick, onMore }: ReactionPickerProps) {
  const choices = selected && !QUICK.includes(selected) ? [...QUICK, selected] : QUICK

  return (
    <div className="chat-reaction-picker" role="group" aria-label="Reactions">
      {choices.map((emoji) => (
        <button
          key={emoji}
          type="button"
          className={`chat-reaction-choice${emoji === selected ? ' chat-reaction-choice--selected' : ''}`}
          aria-label={`React with ${emoji}`}
          aria-pressed={emoji === selected}
          onClick={() => onPick(emoji)}
        >
          {emoji}
        </button>
      ))}
      <button
        type="button"
        className="chat-reaction-choice chat-reaction-more"
        aria-label="More reactions"
        aria-haspopup="dialog"
        aria-expanded={moreOpen}
        onClick={(event) => onMore(event.currentTarget.getBoundingClientRect())}
      >
        +
      </button>
    </div>
  )
}

export default ReactionPicker

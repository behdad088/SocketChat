import { REACTIONS } from '../store/reducers/messages.ts'

interface ReactionPickerProps {
  selected: string | null
  onPick(emoji: string): void
}

function ReactionPicker({ selected, onPick }: ReactionPickerProps) {
  return (
    <div className="chat-reaction-picker" role="group" aria-label="Reactions">
      {REACTIONS.map((emoji) => (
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
    </div>
  )
}

export default ReactionPicker

import EmojiPicker from 'emoji-picker-react'
import { EMOJI_PANEL_SIZE } from '../popover.ts'

interface EmojiPanelProps {
  onPick(emoji: string): void
}

function EmojiPanel({ onPick }: EmojiPanelProps) {
  return (
    <EmojiPicker
      theme="auto"
      width={EMOJI_PANEL_SIZE.width}
      height={EMOJI_PANEL_SIZE.height}
      previewConfig={{ showPreview: false }}
      onEmojiClick={(data) => onPick(data.emoji)}
    />
  )
}

export default EmojiPanel

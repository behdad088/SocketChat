import { lazy, Suspense, type ComponentType, type CSSProperties } from 'react'

interface EmojiPanelProps {
  onPick(emoji: string): void
}

const EmojiPanel = lazy<ComponentType<EmojiPanelProps>>(() =>
  import('./EmojiPanel.tsx').catch(() => ({ default: LoadFailed })),
)

function LoadFailed() {
  return (
    <p className="chat-emoji-status" role="alert">
      Couldn't load emoji. Reload the page to try again.
    </p>
  )
}

interface EmojiPopoverProps {
  label: string
  className: string
  style?: CSSProperties
  onPick(emoji: string): void
}

function EmojiPopover({ label, className, style, onPick }: EmojiPopoverProps) {
  return (
    <div className={`chat-emoji-popover ${className}`} role="dialog" aria-label={label} style={style}>
      <Suspense fallback={<p className="chat-emoji-status">Loading emoji…</p>}>
        <EmojiPanel onPick={onPick} />
      </Suspense>
    </div>
  )
}

export default EmojiPopover

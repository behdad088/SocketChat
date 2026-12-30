import { useCallback, useRef, useState } from 'react'
import type { Channel } from '../model.ts'
import { useChatStore, type PreferencesChange } from '../store/chatStore.ts'
import { useDismiss } from './useDismiss.ts'

interface MenuItem {
  label: string
  change: PreferencesChange
}

function menuItems(channel: Channel): MenuItem[] {
  if (channel.state === 'archived') return [{ label: 'Unarchive chat', change: { state: 'active' } }]
  return [
    channel.isPinned
      ? { label: 'Unpin chat', change: { isPinned: false } }
      : { label: 'Pin chat', change: { isPinned: true } },
    channel.state === 'muted'
      ? { label: 'Unmute notifications', change: { state: 'active' } }
      : { label: 'Mute notifications', change: { state: 'muted' } },
    { label: 'Archive chat', change: { state: 'archived' } },
  ]
}

function RowMenu({ channel }: { channel: Channel }) {
  const setPreferences = useChatStore((store) => store.setPreferences)
  const [open, setOpen] = useState(false)
  const [failed, setFailed] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const close = useCallback(() => {
    setOpen(false)
    setFailed(false)
  }, [])
  useDismiss(open, ref, close)

  const choose = async (change: PreferencesChange) => {
    try {
      await setPreferences(channel.conversationId, change)
      close()
    } catch {
      setFailed(true)
    }
  }

  return (
    <div className={`chat-row-menu${open ? ' chat-row-menu--open' : ''}`} ref={ref}>
      <button
        type="button"
        className="chat-icon-button chat-row-menu-button"
        aria-label={`Chat options for ${channel.peer.displayName}`}
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
      >
        ⌄
      </button>
      {open && (
        <div className="chat-menu-panel" role="menu">
          {menuItems(channel).map((item) => (
            <button key={item.label} type="button" role="menuitem" onClick={() => void choose(item.change)}>
              {item.label}
            </button>
          ))}
          {failed && <p role="alert" className="chat-error">Couldn't update the chat. Try again.</p>}
        </div>
      )}
    </div>
  )
}

export default RowMenu

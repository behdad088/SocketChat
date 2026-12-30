import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../../auth/AuthContext.tsx'
import EnableNotificationsButton from '../../notifications/EnableNotificationsButton.tsx'

function ChatMenu() {
  const { email, logout } = useAuth()
  const [open, setOpen] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const close = (event: MouseEvent | KeyboardEvent) => {
      if (event instanceof KeyboardEvent && event.key !== 'Escape') return
      if (event instanceof MouseEvent && menuRef.current?.contains(event.target as Node)) return
      setOpen(false)
    }
    document.addEventListener('mousedown', close)
    document.addEventListener('keydown', close)
    return () => {
      document.removeEventListener('mousedown', close)
      document.removeEventListener('keydown', close)
    }
  }, [open])

  return (
    <div className="chat-menu" ref={menuRef}>
      <button
        type="button"
        className="chat-icon-button"
        aria-label="Menu"
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
      >
        ⋮
      </button>
      {open && (
        <div className="chat-menu-panel" role="menu">
          {email && <p className="chat-menu-email">{email}</p>}
          <EnableNotificationsButton />
          <button type="button" role="menuitem" onClick={() => void logout()}>
            Sign out
          </button>
        </div>
      )}
    </div>
  )
}

export default ChatMenu

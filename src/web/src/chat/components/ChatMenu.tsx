import { useCallback, useRef, useState } from 'react'
import { useAuth } from '../../auth/AuthContext.tsx'
import EnableNotificationsButton from '../../notifications/EnableNotificationsButton.tsx'
import { useDismiss } from './useDismiss.ts'

function ChatMenu() {
  const { email, logout } = useAuth()
  const [open, setOpen] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)

  const close = useCallback(() => setOpen(false), [])
  useDismiss(open, menuRef, close)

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

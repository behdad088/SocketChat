import { useCallback, useRef, useState } from 'react'
import { useAuth } from '../../auth/AuthContext.tsx'
import NotificationsSwitch from '../../notifications/NotificationsSwitch.tsx'
import { useChatStore } from '../store/chatStore.ts'
import { useDismiss } from './useDismiss.ts'

function ReadReceiptsSwitch() {
  const readReceipts = useChatStore((store) => store.readReceipts)
  const updateReadReceipts = useChatStore((store) => store.updateReadReceipts)
  const [working, setWorking] = useState(false)
  const [failed, setFailed] = useState(false)

  const toggle = async () => {
    setWorking(true)
    setFailed(false)
    try {
      await updateReadReceipts(!readReceipts)
    } catch {
      setFailed(true)
    } finally {
      setWorking(false)
    }
  }

  return (
    <div className="chat-setting">
      <button
        type="button"
        role="switch"
        aria-checked={readReceipts === true}
        aria-label="Read receipts"
        className="chat-switch"
        disabled={readReceipts === null || working}
        onClick={() => void toggle()}
      >
        <span>Read receipts</span>
        <span className="chat-switch-track" aria-hidden="true" />
      </button>
      <p className="chat-setting-note">
        {failed ? 'Could not change read receipts. Try again.' : 'When off, neither of you sees ✓✓.'}
      </p>
    </div>
  )
}

function SettingsMenu() {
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
          <ReadReceiptsSwitch />
          <NotificationsSwitch />
          <button type="button" role="menuitem" onClick={() => void logout()}>
            Sign out
          </button>
        </div>
      )}
    </div>
  )
}

export default SettingsMenu

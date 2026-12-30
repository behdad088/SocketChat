import { useEffect, useState } from 'react'
import {
  disableNotifications,
  enableNotifications,
  isSubscribed,
  type EnableResult,
} from './notifications.ts'

type Status = 'checking' | 'working' | 'on' | 'off' | 'error' | Exclude<EnableResult, 'enabled'>

const MESSAGES: Partial<Record<Status, string>> = {
  denied: 'Notifications are blocked for this site in your browser settings.',
  unsupported: 'This browser does not support notifications.',
  unavailable: 'Notifications are not set up on the server.',
  error: 'Could not change notifications. Try again.',
}

function NotificationsSwitch() {
  const [status, setStatus] = useState<Status>('checking')

  useEffect(() => {
    let current = true
    isSubscribed().then((subscribed) => current && setStatus(subscribed ? 'on' : 'off'))
    return () => {
      current = false
    }
  }, [])

  const on = status === 'on'
  const toggle = async () => {
    setStatus('working')
    try {
      if (on) {
        await disableNotifications()
        setStatus('off')
      } else {
        const result = await enableNotifications()
        setStatus(result === 'enabled' ? 'on' : result)
      }
    } catch {
      setStatus('error')
    }
  }

  const message = MESSAGES[status]
  return (
    <div className="chat-setting">
      <button
        type="button"
        role="switch"
        aria-checked={on}
        aria-label="Notifications"
        className="chat-switch"
        disabled={status === 'checking' || status === 'working'}
        onClick={() => void toggle()}
      >
        <span>Notifications</span>
        <span className="chat-switch-track" aria-hidden="true" />
      </button>
      {message && <p className="chat-setting-note">{message}</p>}
    </div>
  )
}

export default NotificationsSwitch

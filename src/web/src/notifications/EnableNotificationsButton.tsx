import { useState } from 'react'
import { enableNotifications, type EnableResult } from './notifications.ts'

type Status = 'idle' | 'working' | 'error' | EnableResult

const MESSAGES: Partial<Record<Status, string>> = {
  enabled: 'Notifications are on.',
  denied: 'Notifications are blocked for this site in your browser settings.',
  unsupported: 'This browser does not support notifications.',
  unavailable: 'Notifications are not set up on the server.',
  error: 'Could not turn on notifications. Try again.',
}

function EnableNotificationsButton() {
  const [status, setStatus] = useState<Status>('idle')

  const enable = async () => {
    setStatus('working')
    try {
      setStatus(await enableNotifications())
    } catch {
      setStatus('error')
    }
  }

  const message = MESSAGES[status]
  return (
    <div>
      <button
        type="button"
        disabled={status === 'working' || status === 'enabled'}
        onClick={() => void enable()}
      >
        Enable notifications
      </button>
      {message && <p role="status">{message}</p>}
    </div>
  )
}

export default EnableNotificationsButton

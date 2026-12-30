import { useChatStore } from '../store/chatStore.ts'

const LABELS = {
  connecting: 'Connecting…',
  reconnecting: 'Reconnecting…',
  disconnected: 'Offline. Messages will send when the connection is back.',
} as const

function ConnectionBanner() {
  const connection = useChatStore((store) => store.connection)
  if (connection === 'connected') return null

  return (
    <div className="chat-banner" role="status">
      {LABELS[connection]}
    </div>
  )
}

export default ConnectionBanner

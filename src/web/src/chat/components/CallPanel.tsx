import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { callController } from '../call/callController.ts'
import { callStatusText } from '../call/callStatus.ts'
import { useChatStore } from '../store/chatStore.ts'
import Avatar from './Avatar.tsx'

const TICK_MS = 1_000

function CallPanel() {
  const call = useChatStore((store) => store.call)
  const peer = useChatStore((store) => (store.call ? store.channels[store.call.conversationId]?.peer : undefined))
  const [now, setNow] = useState(() => Date.now())

  const connected = call?.phase === 'connected'
  useEffect(() => {
    if (!connected) return
    setNow(Date.now())
    const timer = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(timer)
  }, [connected])

  // The incoming-call view covers a call that is only ringing in this tab.
  if (!call || (call.direction === 'incoming' && call.phase === 'ringing' && !call.bound)) return null

  const name = peer ? (peer.isDeleted ? 'Deleted user' : peer.displayName) : 'Unknown caller'
  const ended = call.phase === 'ended'
  const ticking = connected && !call.reconnecting

  return (
    <section className={`chat-call-panel${ended ? ' chat-call-panel--ended' : ''}`} aria-label="Voice call">
      <Avatar name={name} seed={call.peerId} />
      <div className="chat-call-panel-title">
        <Link to={`/c/${call.conversationId}`}>{name}</Link>
        <p role={ticking ? 'timer' : 'status'}>{callStatusText(call, connected ? now : Date.now())}</p>
      </div>
      {!ended && (
        <div className="chat-call-panel-actions">
          <button
            type="button"
            className="chat-call-action"
            aria-pressed={call.muted}
            onClick={() => callController()?.setMuted(!call.muted)}
          >
            {call.muted ? 'Unmute' : 'Mute'}
          </button>
          <button
            type="button"
            className="chat-call-action chat-call-action--end"
            onClick={() => callController()?.end()}
          >
            End
          </button>
        </div>
      )}
    </section>
  )
}

export default CallPanel

import { Link } from 'react-router-dom'
import { callController } from '../call/callController.ts'
import { callStatusText, shownCall } from '../call/callStatus.ts'
import { useChatStore } from '../store/chatStore.ts'
import Avatar from './Avatar.tsx'
import { useCallClock } from './useCallClock.ts'

function CallPanel() {
  const call = useChatStore((store) => shownCall(store.call))
  const peer = useChatStore((store) => (store.call ? store.channels[store.call.conversationId]?.peer : undefined))
  const now = useCallClock(call)

  if (!call) return null
  const connected = call.phase === 'connected'

  const name = peer ? (peer.isDeleted ? 'Deleted user' : peer.displayName) : 'Unknown caller'
  const ended = call.phase === 'ended'
  const ticking = connected && !call.reconnecting

  return (
    <section className={`chat-call-panel${ended ? ' chat-call-panel--ended' : ''}`} aria-label="Voice call">
      <Avatar name={name} seed={call.peerId} />
      <div className="chat-call-panel-title">
        <Link to={`/c/${call.conversationId}`}>{name}</Link>
        <p role={ticking ? 'timer' : 'status'}>{callStatusText(call, now)}</p>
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

import { Link } from 'react-router-dom'
import { callStatusText, shownCall } from '../call/callStatus.ts'
import { useChatStore } from '../store/chatStore.ts'
import { useCallClock } from './useCallClock.ts'

// On phones the chat list hides the call panel, so this bar leads back to the call. CSS hides it on wider screens.
function CallReturnBar() {
  const call = useChatStore((store) => shownCall(store.call))
  const peer = useChatStore((store) => (store.call ? store.channels[store.call.conversationId]?.peer : undefined))
  const now = useCallClock(call)

  if (!call) return null
  const name = peer ? (peer.isDeleted ? 'Deleted user' : peer.displayName) : 'Unknown caller'

  return (
    <Link className="chat-call-return" to={`/c/${call.conversationId}`}>
      <span className="chat-call-return-text">
        <span aria-hidden="true">📞</span> {name} · {callStatusText(call, now)}
      </span>
      <span className="chat-call-return-action">Return</span>
    </Link>
  )
}

export default CallReturnBar

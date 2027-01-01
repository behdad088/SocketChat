import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { callController } from '../call/callController.ts'
import { useChatStore } from '../store/chatStore.ts'
import Avatar from './Avatar.tsx'

function IncomingCallView() {
  const call = useChatStore((store) => store.call)
  const peer = useChatStore((store) => (store.call ? store.channels[store.call.conversationId]?.peer : undefined))
  // What this view did for the call. Decline stays usable while an accept waits for the microphone.
  const [handled, setHandled] = useState<{ callId: string; action: 'accept' | 'decline' } | null>(null)
  const acceptRef = useRef<HTMLButtonElement>(null)
  const navigate = useNavigate()

  const ringing = call?.direction === 'incoming' && call.phase === 'ringing' && !call.bound ? call : null
  const callId = ringing?.callId ?? null
  useEffect(() => {
    if (callId) acceptRef.current?.focus()
    else setHandled(null)
  }, [callId])

  if (!ringing) return null

  const name = peer ? (peer.isDeleted ? 'Deleted user' : peer.displayName) : 'Unknown caller'
  const taken = handled && handled.callId === callId ? handled.action : null
  const act = (action: 'accept' | 'decline') => {
    if (!callId || taken === 'decline' || (action === 'accept' && taken)) return
    setHandled({ callId, action })
    if (action === 'accept') navigate(`/c/${ringing.conversationId}`)
    void callController()?.[action]()
  }

  return (
    <div className="chat-incoming-call" role="dialog" aria-modal="true" aria-label="Incoming voice call">
      <div className="chat-incoming-call-card">
        <Avatar name={name} seed={ringing.peerId} />
        <h2>{name}</h2>
        <p>Incoming voice call…</p>
        <div className="chat-incoming-call-actions">
          <button
            type="button"
            className="chat-call-action chat-call-action--end"
            disabled={taken === 'decline'}
            onClick={() => act('decline')}
          >
            Decline
          </button>
          <button
            ref={acceptRef}
            type="button"
            className="chat-call-action chat-call-action--accept"
            disabled={taken !== null}
            onClick={() => act('accept')}
          >
            Accept
          </button>
        </div>
      </div>
    </div>
  )
}

export default IncomingCallView

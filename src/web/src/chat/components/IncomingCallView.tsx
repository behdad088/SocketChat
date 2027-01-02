import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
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
  const declineRef = useRef<HTMLButtonElement>(null)
  const returnFocus = useRef<HTMLElement | null>(null)
  const navigate = useNavigate()

  const ringing = call?.direction === 'incoming' && call.phase === 'ringing' && !call.bound ? call : null
  const callId = ringing?.callId ?? null
  useEffect(() => {
    if (callId) {
      returnFocus.current ??= document.activeElement instanceof HTMLElement ? document.activeElement : null
      acceptRef.current?.focus()
      return
    }
    setHandled(null)
    const previous = returnFocus.current
    returnFocus.current = null
    if (previous?.isConnected) previous.focus()
  }, [callId])

  if (!ringing) return null

  const name = peer ? (peer.isDeleted ? 'Deleted user' : peer.displayName) : 'Unknown caller'
  const taken = handled && handled.callId === callId ? handled.action : null
  const act = (action: 'accept' | 'decline') => {
    if (!callId || taken === 'decline' || (action === 'accept' && taken)) return
    setHandled({ callId, action })
    if (action === 'accept') {
      declineRef.current?.focus()
      navigate(`/c/${ringing.conversationId}`)
    }
    void callController()?.[action]()
  }

  const keepFocus = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== 'Tab') return
    const buttons = [declineRef.current, acceptRef.current].filter((button) => button && !button.disabled)
    const index = buttons.indexOf(document.activeElement as HTMLButtonElement)
    const next = buttons[(index + (event.shiftKey ? buttons.length - 1 : 1)) % buttons.length]
    event.preventDefault()
    next?.focus()
  }

  return (
    <div
      className="chat-incoming-call"
      role="dialog"
      aria-modal="true"
      aria-label="Incoming voice call"
      onKeyDown={keepFocus}
    >
      <div className="chat-incoming-call-card">
        <Avatar name={name} seed={ringing.peerId} />
        <h2>{name}</h2>
        <p>Incoming voice call…</p>
        <div className="chat-incoming-call-actions">
          <button
            ref={declineRef}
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

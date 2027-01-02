import type {
  CallAcceptedNotification,
  CallEndedNotification,
  CallUpdatedNotification,
  IncomingCallNotification,
} from '../../api/types.ts'
import type { ActiveCall, CallProblem, ChatData } from '../../model.ts'

const idle: Omit<ActiveCall, 'callId' | 'conversationId' | 'peerId' | 'direction' | 'phase' | 'bound'> = {
  calleeReachable: null,
  reconnecting: false,
  muted: false,
  connectedAt: null,
  outcome: null,
  durationSeconds: null,
  problem: null,
}

function withCall(state: ChatData, update: (call: ActiveCall) => ActiveCall | null): ChatData {
  if (!state.call) return state
  return { ...state, call: update(state.call) }
}

function withThisCall(state: ChatData, callId: string, update: (call: ActiveCall) => ActiveCall | null): ChatData {
  if (state.call?.callId !== callId) return state
  return withCall(state, update)
}

export function callStarting(state: ChatData, conversationId: string, peerId: string): ChatData {
  if (state.call) return state
  const call: ActiveCall = {
    ...idle,
    callId: null,
    conversationId,
    peerId,
    direction: 'outgoing',
    phase: 'calling',
    bound: true,
  }
  return { ...state, call }
}

export function callStartAnswered(state: ChatData, result: { callId: string; calleeReachable: boolean }): ChatData {
  return withCall(state, (call) =>
    call.direction === 'outgoing' && call.callId === null
      ? { ...call, callId: result.callId, calleeReachable: result.calleeReachable }
      : call,
  )
}

// A user is locked for the whole ring, so a new IncomingCall means the call that only rang here is over.
export function incomingCall(state: ChatData, notification: IncomingCallNotification): ChatData {
  const held = state.call
  if (held && !(held.direction === 'incoming' && held.phase === 'ringing' && !held.bound)) return state
  if (held?.callId === notification.callId) return state
  const call: ActiveCall = {
    ...idle,
    callId: notification.callId,
    conversationId: notification.conversationId,
    peerId: notification.callerId,
    direction: 'incoming',
    phase: 'ringing',
    bound: false,
  }
  return { ...state, call }
}

export function callAnswering(state: ChatData): ChatData {
  return withCall(state, (call) =>
    call.direction === 'incoming' && call.phase === 'ringing' ? { ...call, phase: 'connecting', bound: true } : call,
  )
}

export function callAccepted(state: ChatData, notification: CallAcceptedNotification): ChatData {
  return withThisCall(state, notification.callId, (call) =>
    call.direction === 'outgoing' && (call.phase === 'calling' || call.phase === 'ringing')
      ? { ...call, phase: 'connecting' }
      : call,
  )
}

export function callUpdated(state: ChatData, notification: CallUpdatedNotification): ChatData {
  return withThisCall(state, notification.callId, (call) => {
    if (call.phase === 'ended') return call
    switch (notification.state) {
      case 'ringing':
        return call.phase === 'calling' || call.phase === 'ringing'
          ? { ...call, phase: 'ringing', reconnecting: false }
          : call
      case 'connecting':
        if (!call.bound) return null
        return call.phase === 'calling' || call.phase === 'ringing'
          ? { ...call, phase: 'connecting', reconnecting: false }
          : call
      case 'connected':
        return { ...call, phase: 'connected', reconnecting: false }
      case 'reconnecting':
        return call.bound ? { ...call, reconnecting: true } : call
    }
  })
}

export function mediaConnected(state: ChatData, now: number): ChatData {
  return withCall(state, (call) =>
    call.phase === 'ended'
      ? call
      : { ...call, phase: 'connected', connectedAt: call.connectedAt ?? now, reconnecting: false },
  )
}

export function callReconnecting(state: ChatData, reconnecting: boolean): ChatData {
  return withCall(state, (call) => (call.phase === 'ended' ? call : { ...call, reconnecting }))
}

export function callMuted(state: ChatData, muted: boolean): ChatData {
  return withCall(state, (call) => ({ ...call, muted }))
}

export function callHungUp(state: ChatData, outcome: string | null): ChatData {
  return withCall(state, (call) =>
    call.phase === 'ended' ? call : { ...call, phase: 'ended', outcome, reconnecting: false },
  )
}

export function callProblem(state: ChatData, problem: CallProblem): ChatData {
  return withCall(state, (call) => ({ ...call, phase: 'ended', problem, bound: true, reconnecting: false }))
}

export function callEnded(state: ChatData, notification: CallEndedNotification): ChatData {
  return withThisCall(state, notification.callId, (call) =>
    call.bound
      ? {
          ...call,
          phase: 'ended',
          outcome: notification.outcome,
          durationSeconds: notification.durationSeconds,
          reconnecting: false,
        }
      : null,
  )
}

export function callCleared(state: ChatData, callId: string | null): ChatData {
  return state.call?.phase === 'ended' && state.call.callId === callId ? { ...state, call: null } : state
}

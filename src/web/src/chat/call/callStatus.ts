import { formatCallDuration } from '../format.ts'
import type { ActiveCall, CallProblem } from '../model.ts'
import { callText } from './callText.ts'

const PROBLEMS: Record<CallProblem, string> = {
  mic_denied: "Microphone blocked. Allow it for this site in your browser's settings, then try again.",
  no_mic: 'No microphone found.',
  mic_failed: "Couldn't use the microphone. Another app may be using it.",
  insecure_context: 'Calls need a secure (https) connection.',
  busy: 'On another call.',
  unavailable: 'Calls are unavailable right now.',
  rate_limited: 'Too many calls. Wait a moment.',
  failed: 'Call failed.',
}

export function problemText(problem: CallProblem): string {
  return PROBLEMS[problem]
}

export function callStatusText(call: ActiveCall, now: number): string {
  if (call.phase === 'ended') {
    if (call.problem) return problemText(call.problem)
    if (!call.outcome) return 'Call ended'
    const asCaller = call.direction === 'outgoing'
    return callText({ outcome: call.outcome, durationSeconds: call.durationSeconds }, asCaller).text.replace(/^📞 /, '')
  }
  if (call.reconnecting) return 'Reconnecting…'
  switch (call.phase) {
    case 'calling':
      return 'Calling…'
    case 'ringing':
      return call.direction === 'outgoing' ? 'Ringing…' : 'Incoming voice call…'
    case 'connecting':
      return 'Connecting…'
    case 'connected':
      return formatCallDuration(Math.max(0, Math.floor((now - (call.connectedAt ?? now)) / 1000)))
  }
}

// The incoming-call view covers a call that is only ringing in this tab; every other held call shows.
export function shownCall(call: ActiveCall | null): ActiveCall | null {
  if (!call || (call.direction === 'incoming' && call.phase === 'ringing' && !call.bound)) return null
  return call
}

import { formatCallDuration } from '../format.ts'

export interface CallText {
  text: string
  missed: boolean
}

const AS_CALLER: Record<string, string> = {
  missed: 'No answer',
  declined: 'Call declined',
  busy: 'Busy',
  failed: 'Call failed',
}

const AS_CALLEE: Record<string, string> = {
  missed: 'Missed voice call',
  declined: 'Declined voice call',
  busy: 'Missed voice call',
  failed: 'Call failed',
}

export function callText(call: { outcome: string; durationSeconds: number | null }, asCaller: boolean): CallText {
  if (call.outcome === 'completed' && call.durationSeconds) {
    return { text: `📞 Voice call · ${formatCallDuration(call.durationSeconds)}`, missed: false }
  }
  const labels = asCaller ? AS_CALLER : AS_CALLEE
  const label = Object.hasOwn(labels, call.outcome) ? labels[call.outcome] : undefined
  if (!label) return { text: '📞 Voice call', missed: false }
  return { text: `📞 ${label}`, missed: !asCaller && (call.outcome === 'missed' || call.outcome === 'busy') }
}

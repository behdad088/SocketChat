import { describe, expect, it } from 'vitest'
import type { ActiveCall, CallProblem } from '../model.ts'
import { activeCall } from '../../test/chatFixtures.ts'
import { callStatusText, problemText } from './callStatus.ts'

describe('callStatusText', () => {
  it.each<[string, Partial<ActiveCall>, number, string]>([
    ['calling', { phase: 'calling', connectedAt: null }, 0, 'Calling…'],
    ['outgoing ringing', { phase: 'ringing', connectedAt: null }, 0, 'Ringing…'],
    [
      'incoming ringing',
      { phase: 'ringing', direction: 'incoming', bound: false, connectedAt: null },
      0,
      'Incoming voice call…',
    ],
    ['connecting', { phase: 'connecting', connectedAt: null }, 0, 'Connecting…'],
    ['connected at the start', {}, 0, '0:00'],
    ['connected for 4:12', {}, 252_000, '4:12'],
    ['reconnecting', { reconnecting: true }, 5_000, 'Reconnecting…'],
    ['missed, as the caller', { phase: 'ended', outcome: 'missed' }, 0, 'No answer'],
    ['missed, as the callee', { phase: 'ended', outcome: 'missed', direction: 'incoming' }, 0, 'Missed voice call'],
    ['completed', { phase: 'ended', outcome: 'completed', durationSeconds: 42 }, 0, 'Voice call · 0:42'],
    ['ended without an outcome', { phase: 'ended' }, 0, 'Call ended'],
    ['ended with a problem', { phase: 'ended', outcome: 'declined', problem: 'busy' }, 0, 'On another call.'],
  ])('%s', (_, overrides, now, expected) => {
    expect(callStatusText(activeCall(overrides), now)).toBe(expected)
  })
})

describe('problemText', () => {
  it.each<[CallProblem, string]>([
    ['mic_denied', "Microphone blocked. Allow it for this site in your browser's settings, then try again."],
    ['no_mic', 'No microphone found.'],
    ['mic_failed', "Couldn't use the microphone. Another app may be using it."],
    ['insecure_context', 'Calls need a secure (https) connection.'],
    ['busy', 'On another call.'],
    ['unavailable', 'Calls are unavailable right now.'],
    ['rate_limited', 'Too many calls. Wait a moment.'],
    ['failed', 'Call failed.'],
  ])('%s', (problem, expected) => {
    expect(problemText(problem)).toBe(expected)
  })
})

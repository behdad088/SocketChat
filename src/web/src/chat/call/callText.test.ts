import { describe, expect, it } from 'vitest'
import { callText } from './callText.ts'

describe('callText', () => {
  it.each([
    ['completed', 252, true, '📞 Voice call · 4:12', false],
    ['completed', 252, false, '📞 Voice call · 4:12', false],
    ['missed', null, true, '📞 No answer', false],
    ['missed', null, false, '📞 Missed voice call', true],
    ['declined', null, true, '📞 Call declined', false],
    ['declined', null, false, '📞 Declined voice call', false],
    ['busy', null, true, '📞 Busy', false],
    ['busy', null, false, '📞 Missed voice call', true],
    ['failed', null, true, '📞 Call failed', false],
    ['failed', null, false, '📞 Call failed', false],
    ['completed', 0, true, '📞 Voice call', false],
    ['completed', null, false, '📞 Voice call', false],
    ['transferred', null, false, '📞 Voice call', false],
  ])('%s after %s s, as the caller: %s → %s', (outcome, durationSeconds, asCaller, text, missed) => {
    expect(callText({ outcome, durationSeconds }, asCaller)).toEqual({ text, missed })
  })

  it('falls back for an outcome that names an object key', () => {
    expect(callText({ outcome: 'constructor', durationSeconds: null }, false)).toEqual({ text: '📞 Voice call', missed: false })
    expect(callText({ outcome: 'constructor', durationSeconds: null }, true)).toEqual({ text: '📞 Voice call', missed: false })
  })
})

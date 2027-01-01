import { describe, expect, it } from 'vitest'
import { hubErrorCode, hubErrorText } from './hubClient.ts'

describe('hubErrorCode', () => {
  it('reads the code from a HubException message', () => {
    const error = new Error(
      "An unexpected error occurred invoking 'SendMessage' on the server. HubException: not_saved_yet",
    )
    expect(hubErrorCode(error)).toBe('not_saved_yet')
  })

  it('reads rate_limited from a HubException', () => {
    const error = new Error(
      "An unexpected error occurred invoking 'SendMessage' on the server. HubException: rate_limited",
    )
    expect(hubErrorCode(error)).toBe('rate_limited')
    expect(hubErrorText('rate_limited')).toBe("You're doing that too fast. Wait a moment.")
  })

  it('reads busy from a HubException', () => {
    const error = new Error("An unexpected error occurred invoking 'StartCall' on the server. HubException: busy")
    expect(hubErrorCode(error)).toBe('busy')
  })

  it('returns unknown for a code it does not know', () => {
    expect(hubErrorCode(new Error('HubException: something_else'))).toBe('unknown')
  })

  it('returns disconnected when the connection closed during the call', () => {
    const error = new Error('Invocation canceled due to the underlying connection being closed.')
    expect(hubErrorCode(error)).toBe('disconnected')
  })

  it('returns unknown for anything else', () => {
    expect(hubErrorCode('boom')).toBe('unknown')
  })
})

describe('hubErrorText', () => {
  it.each([
    ['expired', 'You can only change a message for 15 minutes'],
    ['not_saved_yet', 'This message is still being sent'],
    ['deleted', 'This message was deleted'],
    ['unavailable', 'Chat is unavailable. Try again.'],
    ['disconnected', 'Chat is unavailable. Try again.'],
    ['conflict', 'Something went wrong'],
    ['unknown', 'Something went wrong'],
  ] as const)('%s → %s', (code, text) => {
    expect(hubErrorText(code)).toBe(text)
  })
})

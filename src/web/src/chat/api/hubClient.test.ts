import { describe, expect, it } from 'vitest'
import { hubErrorCode } from './hubClient.ts'

describe('hubErrorCode', () => {
  it('reads the code from a HubException message', () => {
    const error = new Error(
      "An unexpected error occurred invoking 'SendMessage' on the server. HubException: not_saved_yet",
    )
    expect(hubErrorCode(error)).toBe('not_saved_yet')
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

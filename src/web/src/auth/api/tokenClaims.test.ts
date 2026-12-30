import { describe, expect, it } from 'vitest'
import { fakeJwt } from '../../test/jwt.ts'
import { userIdFromToken } from './tokenClaims.ts'

describe('userIdFromToken', () => {
  it('returns the sub claim', () => {
    expect(userIdFromToken(fakeJwt({ sub: 'u1' }))).toBe('u1')
  })

  it('returns null for something that is not a token', () => {
    expect(userIdFromToken('not-a-token')).toBeNull()
  })

  it('returns null for a token without sub', () => {
    expect(userIdFromToken(fakeJwt({ name: 'test' }))).toBeNull()
  })
})

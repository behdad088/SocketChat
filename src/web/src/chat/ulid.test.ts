import { describe, expect, it } from 'vitest'
import { compareIds, MIN_ULID } from './ulid.ts'

describe('compareIds', () => {
  it('orders ids by time and then randomness', () => {
    expect(compareIds('01KX6WMD905AN68KKFWQVDNCHA', '01KX6WMD905AN68KKFWQVDNCHB')).toBeLessThan(0)
    expect(compareIds('01KX6WMD905AN68KKFWQVDNCHB', '01KX6WMD905AN68KKFWQVDNCHA')).toBeGreaterThan(0)
    expect(compareIds('01KX6WMD905AN68KKFWQVDNCHA', '01KX6WMD905AN68KKFWQVDNCHA')).toBe(0)
  })

  it('sorts MIN_ULID before any real id', () => {
    expect(compareIds(MIN_ULID, '00000000000000000000000001')).toBeLessThan(0)
  })
})

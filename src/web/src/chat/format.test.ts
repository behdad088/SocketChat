import { describe, expect, it } from 'vitest'
import { formatCallDuration, formatLastSeen, formatListTime } from './format.ts'

// Wednesday 30 December 2026, 15:00 local time.
const now = new Date(2026, 11, 30, 15, 0)
const at = (day: number, hours: number, minutes: number) => new Date(2026, 11, day, hours, minutes).toISOString()

describe('formatListTime', () => {
  it('shows the time for today', () => {
    expect(formatListTime(at(30, 12, 41), now)).toBe('12:41')
  })

  it('shows Yesterday', () => {
    expect(formatListTime(at(29, 23, 59), now)).toBe('Yesterday')
  })

  it('shows the weekday within the last week', () => {
    expect(formatListTime(at(26, 9, 0), now)).toBe('Sat')
  })

  it('shows the date for anything older', () => {
    expect(formatListTime(at(20, 9, 0), now)).toBe('20/12/2026')
  })
})

describe('formatLastSeen', () => {
  it('shows today with the time', () => {
    expect(formatLastSeen(at(30, 12, 41), now)).toBe('last seen today at 12:41')
  })

  it('shows yesterday with the time', () => {
    expect(formatLastSeen(at(29, 9, 5), now)).toBe('last seen yesterday at 09:05')
  })

  it('shows the date for anything older', () => {
    expect(formatLastSeen(at(20, 9, 0), now)).toBe('last seen 20/12/2026')
  })

  it('says nothing when the time is unknown', () => {
    expect(formatLastSeen(null, now)).toBe('')
  })
})

describe('formatCallDuration', () => {
  it.each([
    [252, '4:12'],
    [5, '0:05'],
    [3723, '1:02:03'],
  ])('%i seconds → %s', (seconds, expected) => {
    expect(formatCallDuration(seconds)).toBe(expected)
  })
})

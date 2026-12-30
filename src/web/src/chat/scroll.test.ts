import { describe, expect, it } from 'vitest'
import { nextScrollTop, type ListSnapshot } from './scroll.ts'

const snapshot = (overrides: Partial<ListSnapshot> = {}): ListSnapshot => ({
  firstId: 'B',
  lastId: 'Y',
  lastFromMe: false,
  scrollHeight: 2000,
  ...overrides,
})

describe('nextScrollTop', () => {
  it('starts at the bottom', () => {
    expect(nextScrollTop(null, snapshot(), 0, false)).toBe(2000)
  })

  it('keeps the reader in place when an older page is added above', () => {
    expect(nextScrollTop(snapshot(), snapshot({ firstId: 'A', scrollHeight: 2600 }), 40, false)).toBe(640)
  })

  it('leaves the view alone when a message arrives below while reading higher up', () => {
    expect(nextScrollTop(snapshot(), snapshot({ lastId: 'Z', scrollHeight: 2100 }), 300, false)).toBeNull()
  })

  it('keeps the reader in place for an older page that lands after a new message', () => {
    const afterNew = snapshot({ lastId: 'Z', scrollHeight: 2100 })

    expect(nextScrollTop(afterNew, snapshot({ firstId: 'A', lastId: 'Z', scrollHeight: 2700 }), 40, false)).toBe(640)
  })

  it('follows new messages while at the bottom', () => {
    expect(nextScrollTop(snapshot(), snapshot({ lastId: 'Z', scrollHeight: 2100 }), 1500, true)).toBe(2100)
  })

  it('jumps to the bottom for your own new message', () => {
    expect(nextScrollTop(snapshot(), snapshot({ lastId: 'Z', lastFromMe: true, scrollHeight: 2100 }), 300, false)).toBe(2100)
  })

  it('does not pull a reader down when an existing message of yours changes', () => {
    const before = snapshot({ lastFromMe: true })

    expect(nextScrollTop(before, snapshot({ lastFromMe: true, scrollHeight: 2030 }), 300, false)).toBeNull()
  })
})

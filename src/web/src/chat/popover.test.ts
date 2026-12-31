import { describe, expect, it } from 'vitest'
import { placePopover } from './popover.ts'

const size = { width: 320, height: 400 }
const viewport = { width: 1200, height: 900 }

describe('placePopover', () => {
  it('opens below the anchor when it fits, right edges aligned', () => {
    const anchor = { top: 100, bottom: 130, right: 600 }

    expect(placePopover(anchor, size, viewport)).toEqual({ top: 134, left: 280 })
  })

  it('opens above the anchor when there is no room below', () => {
    const anchor = { top: 700, bottom: 730, right: 600 }

    expect(placePopover(anchor, size, viewport)).toEqual({ top: 296, left: 280 })
  })

  it('keeps clear of the left edge', () => {
    const anchor = { top: 100, bottom: 130, right: 200 }

    expect(placePopover(anchor, size, viewport).left).toBe(8)
  })

  it('keeps clear of the right edge', () => {
    const anchor = { top: 100, bottom: 130, right: 1250 }

    expect(placePopover(anchor, size, viewport).left).toBe(872)
  })

  it('pins to the bottom of a viewport too short for either side', () => {
    const anchor = { top: 300, bottom: 330, right: 600 }

    expect(placePopover(anchor, size, { width: 1200, height: 600 }).top).toBe(192)
  })

  it('never starts above the viewport', () => {
    const anchor = { top: 100, bottom: 130, right: 600 }

    expect(placePopover(anchor, size, { width: 1200, height: 300 }).top).toBe(8)
  })
})

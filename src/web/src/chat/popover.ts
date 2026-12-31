export interface Size {
  width: number
  height: number
}

export interface Anchor {
  top: number
  bottom: number
  right: number
}

export interface Placement {
  top: number
  left: number
}

export const EMOJI_PANEL_SIZE: Size = { width: 320, height: 400 }

const GAP = 4
const MARGIN = 8

export function placePopover(anchor: Anchor, size: Size, viewport: Size): Placement {
  const left = Math.max(MARGIN, Math.min(anchor.right - size.width, viewport.width - size.width - MARGIN))
  const below = anchor.bottom + GAP
  const above = anchor.top - GAP - size.height
  const top =
    below + size.height <= viewport.height - MARGIN
      ? below
      : above >= MARGIN
        ? above
        : Math.max(MARGIN, viewport.height - size.height - MARGIN)
  return { top, left }
}

import { compareIds } from './ulid.ts'

export interface ListSnapshot {
  firstId: string | null
  lastId: string | null
  lastFromMe: boolean
  scrollHeight: number
}

// The scrollTop the message list should take after a render, or null to leave it where the reader put it.
export function nextScrollTop(
  previous: ListSnapshot | null,
  next: ListSnapshot,
  scrollTop: number,
  atBottom: boolean,
): number | null {
  if (!previous || previous.lastId === null) return next.scrollHeight

  const prepended =
    previous.firstId !== null && next.firstId !== null && compareIds(next.firstId, previous.firstId) < 0
  if (prepended) return scrollTop + (next.scrollHeight - previous.scrollHeight)

  const appendedByMe = next.lastId !== previous.lastId && next.lastFromMe
  if (appendedByMe || atBottom) return next.scrollHeight
  return null
}

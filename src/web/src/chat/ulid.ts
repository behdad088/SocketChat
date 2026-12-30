export const MIN_ULID = '00000000000000000000000000'

// Uppercase ULIDs of equal length sort by creation time as plain strings.
export function compareIds(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0
}

import type { ChatData, Message } from '../../model.ts'
import { compareIds } from '../../ulid.ts'

export function quotedLoaded(state: ChatData, messageId: string, result: Message | 'missing' | 'failed'): ChatData {
  return { ...state, quoted: { ...state.quoted, [messageId]: result } }
}

// A cached original follows its edits and deletes like a loaded one; an older revision is ignored.
export function quoteUpdated(state: ChatData, message: Message): ChatData {
  const cached = state.quoted[message.id]
  if (typeof cached !== 'object' || !message.revisionId) return state
  if (cached.revisionId && compareIds(message.revisionId, cached.revisionId) <= 0) return state
  return quotedLoaded(state, message.id, message)
}

export function failedQuotesDropped(state: ChatData): ChatData {
  const entries = Object.entries(state.quoted)
  if (!entries.some(([, value]) => value === 'failed')) return state
  return { ...state, quoted: Object.fromEntries(entries.filter(([, value]) => value !== 'failed')) }
}

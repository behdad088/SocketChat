import { emptyChatData, type ChatData, type ConnectionState } from '../../model.ts'
import { failedQuotesDropped } from './quotes.ts'

export function sessionStarted(_state: ChatData, me: string): ChatData {
  return { ...emptyChatData, me, connection: 'connecting' }
}

// A quote that failed to load gets one more try once the connection is back.
export function connectionChanged(state: ChatData, connection: ConnectionState): ChatData {
  const next = { ...state, connection }
  return connection === 'connected' ? failedQuotesDropped(next) : next
}

export function openConversationChanged(state: ChatData, conversationId: string | null): ChatData {
  return { ...state, openConversationId: conversationId }
}

export function settingsLoaded(state: ChatData, readReceipts: boolean): ChatData {
  return { ...state, readReceipts }
}

import { emptyChatData, type ChatData, type ConnectionState } from '../../model.ts'

export function sessionStarted(_state: ChatData, me: string): ChatData {
  return { ...emptyChatData, me, connection: 'connecting' }
}

export function connectionChanged(state: ChatData, connection: ConnectionState): ChatData {
  return { ...state, connection }
}

export function openConversationChanged(state: ChatData, conversationId: string | null): ChatData {
  return { ...state, openConversationId: conversationId }
}

export function settingsLoaded(state: ChatData, readReceipts: boolean): ChatData {
  return { ...state, readReceipts }
}

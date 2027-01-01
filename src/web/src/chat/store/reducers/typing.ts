import type { ChatData } from '../../model.ts'

export function peerTypingChanged(state: ChatData, conversationId: string, typing: boolean): ChatData {
  if ((state.peerTyping[conversationId] === true) === typing) return state
  const peerTyping = { ...state.peerTyping }
  if (typing) peerTyping[conversationId] = true
  else delete peerTyping[conversationId]
  return { ...state, peerTyping }
}

export function peerTypingCleared(state: ChatData): ChatData {
  return Object.keys(state.peerTyping).length === 0 ? state : { ...state, peerTyping: {} }
}

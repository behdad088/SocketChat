import type { Channel, ChatData } from '../model.ts'
import { belongsTo, type ChatListName } from './reducers/channels.ts'

export function selectChatList(state: ChatData, list: ChatListName, filter: string): Channel[] {
  const needle = filter.trim().toLowerCase()
  return Object.values(state.channels)
    .filter((channel) => belongsTo(channel, list))
    // A chat with no messages yet joins the main list with its first message.
    .filter((channel) => list === 'archived' || channel.lastMessageId !== null)
    .filter((channel) => !needle || channel.peer.displayName.toLowerCase().includes(needle))
    .sort(
      (a, b) =>
        Number(b.isPinned) - Number(a.isPinned) ||
        (b.lastMessageAt ?? '').localeCompare(a.lastMessageAt ?? ''),
    )
}

export function selectChannel(state: ChatData, conversationId: string): Channel | undefined {
  return state.channels[conversationId]
}

export function isEmailAddress(text: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(text.trim())
}

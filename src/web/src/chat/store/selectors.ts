import type { Channel, ChatData, Message } from '../model.ts'
import { compareIds } from '../ulid.ts'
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

const NO_MESSAGES: Message[] = []

// A peer's message the server refused was never saved, so it is not shown.
export function selectMessages(state: ChatData, conversationId: string): Message[] {
  const conversation = state.messages[conversationId]
  if (!conversation) return NO_MESSAGES
  return conversation.order
    .map((id) => conversation.byId[id])
    .filter((message) => message.senderId === state.me || (message.status !== 'rejected' && message.status !== 'failed'))
}

export type Quote = { state: 'loaded'; message: Message } | { state: 'loading' } | { state: 'unavailable' }

const LOADING: Quote = { state: 'loading' }
const UNAVAILABLE: Quote = { state: 'unavailable' }

export function selectQuote(state: ChatData, conversationId: string, messageId: string): Quote {
  const loaded = state.messages[conversationId]?.byId[messageId]
  if (loaded) return { state: 'loaded', message: loaded }
  const cached = state.quoted[messageId]
  if (cached === undefined) return LOADING
  if (typeof cached !== 'object' || cached.conversationId !== conversationId) return UNAVAILABLE
  return { state: 'loaded', message: cached }
}

export type Tick = 'clock' | 'sent' | 'read' | 'failed' | 'rejected'

export function selectTick(message: Message, channel: Channel | undefined): Tick {
  switch (message.status) {
    case 'sending':
    case 'pending':
      return 'clock'
    case 'failed':
    case 'rejected':
      return message.status
    case 'saved': {
      const peerRead = channel?.peerLastReadMessageId
      return peerRead && compareIds(peerRead, message.id) >= 0 ? 'read' : 'sent'
    }
  }
}

// The newest saved message from the peer that the caller has not read yet.
export function selectReadTarget(state: ChatData, conversationId: string): string | null {
  const channel = state.channels[conversationId]
  const conversation = state.messages[conversationId]
  if (!channel || !conversation) return null
  for (let index = conversation.order.length - 1; index >= 0; index--) {
    const message = conversation.byId[conversation.order[index]]
    if (message.senderId !== channel.peer.userId || message.status !== 'saved') continue
    const unread = !channel.lastReadMessageId || compareIds(message.id, channel.lastReadMessageId) > 0
    return unread ? message.id : null
  }
  return null
}

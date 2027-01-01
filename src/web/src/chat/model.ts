export type ChannelState = 'active' | 'muted' | 'archived'

export type ConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

export interface Peer {
  userId: string
  displayName: string
  isDeleted: boolean
  isOnline: boolean
  lastOnline: string | null
}

export interface Channel {
  conversationId: string
  peer: Peer
  state: ChannelState
  isPinned: boolean
  unreadCount: number
  lastReadMessageId: string | null
  peerLastReadMessageId: string | null
  lastMessageId: string | null
  lastMessageAt: string | null
  latestMessageBody: string | null
  latestCall: LatestCall | null
}

export interface CallInfo {
  callId: string
  outcome: string
  durationSeconds: number | null
}

export interface LatestCall {
  callerId: string
  outcome: string
  durationSeconds: number | null
}

// sending: invoke not answered; pending: accepted, not saved yet; saved: persisted.
export type MessageStatus = 'sending' | 'pending' | 'saved' | 'failed' | 'rejected'

export interface Reaction {
  userId: string
  emoji: string
}

export interface Message {
  id: string
  conversationId: string
  senderId: string
  content: string
  repliedTo: string | null
  createdAt: string
  revisionId: string | null
  isEdited: boolean
  isDeleted: boolean
  reactions: Reaction[]
  call: CallInfo | null
  status: MessageStatus
  correlationId?: string
  failureReason?: string
}

export interface ConversationMessages {
  order: string[]
  byId: Record<string, Message>
  nextBefore: string | null
  loaded: boolean
}

export interface OutboxEntry {
  correlationId: string
  conversationId: string
  content: string
  tempId: string
  messageId: string | null
  startedAt: number
  repliedTo: string | null
}

export interface ListPage {
  nextCursor: string | null
  loaded: boolean
  failed: boolean
}

export type ProcessedStatus = 'persisted' | 'rejected' | 'failed'

export interface ChatData {
  me: string | null
  readReceipts: boolean | null
  connection: ConnectionState
  openConversationId: string | null
  channels: Record<string, Channel>
  lists: { active: ListPage; archived: ListPage }
  messages: Record<string, ConversationMessages>
  outbox: Record<string, OutboxEntry>
  processed: Record<string, ProcessedStatus>
  // Originals of replies that aren't in the loaded history, by message id.
  quoted: Record<string, Message | 'missing' | 'failed'>
  // Conversations whose peer is typing right now.
  peerTyping: Record<string, true>
}

export const emptyChatData: ChatData = {
  me: null,
  readReceipts: null,
  connection: 'disconnected',
  openConversationId: null,
  channels: {},
  lists: {
    active: { nextCursor: null, loaded: false, failed: false },
    archived: { nextCursor: null, loaded: false, failed: false },
  },
  messages: {},
  outbox: {},
  processed: {},
  quoted: {},
  peerTyping: {},
}

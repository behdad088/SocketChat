import type {
  ChatMessageNotification,
  MessageDto,
  MessagePage,
  MessageProcessedNotification,
  PendingMessageDto,
  ReadReceiptNotification,
} from '../../api/types.ts'
import type {
  Channel,
  ChatData,
  ConversationMessages,
  Message,
  MessageStatus,
  ProcessedStatus,
} from '../../model.ts'
import { quoteUpdated } from './quotes.ts'
import { compareIds } from '../../ulid.ts'

export const LOCAL_ID_PREFIX = 'local:'

// A local id sorts after every ULID, and local ids sort among themselves by when their send started.
export function localId(startedAt: number, correlationId: string): string {
  return `${LOCAL_ID_PREFIX}${String(startedAt).padStart(15, '0')}:${correlationId}`
}

export const emptyConversation: ConversationMessages = { order: [], byId: {}, nextBefore: null, loaded: false }

export function toMessage(
  dto: MessageDto | ChatMessageNotification | PendingMessageDto,
  status: MessageStatus,
): Message {
  if ('senderId' in dto) {
    return {
      id: dto.id,
      conversationId: dto.conversationId,
      senderId: dto.senderId,
      content: dto.content,
      repliedTo: dto.repliedTo,
      createdAt: dto.createdAt,
      revisionId: dto.revisionId,
      isEdited: dto.isEdited,
      isDeleted: dto.isDeleted,
      reactions: dto.reactions.map(({ userId, emoji }) => ({ userId, emoji })),
      call: dto.call
        ? { callId: dto.call.callId, outcome: dto.call.outcome, durationSeconds: dto.call.durationSeconds }
        : null,
      status,
    }
  }
  const saved = 'revision_id' in dto ? dto : null
  return {
    id: dto.id,
    conversationId: dto.conversation_id,
    senderId: dto.sender_id,
    content: dto.content,
    repliedTo: dto.replied_to,
    createdAt: dto.created_at,
    revisionId: saved?.revision_id ?? null,
    isEdited: saved?.is_edited ?? false,
    isDeleted: saved?.is_deleted ?? false,
    reactions: saved?.reactions.map(({ user_id, emoji }) => ({ userId: user_id, emoji })) ?? [],
    call: dto.call
      ? { callId: dto.call.call_id, outcome: dto.call.outcome, durationSeconds: dto.call.duration_seconds }
      : null,
    status,
  }
}

export function statusAfterProcessing(processed: ProcessedStatus | undefined): MessageStatus | null {
  if (processed === 'persisted') return 'saved'
  return processed ?? null
}

// A local id stands for a message the server has not numbered yet, so any real id is newer.
export function isNewerThan(id: string, current: string | null): boolean {
  return current === null || current.startsWith(LOCAL_ID_PREFIX) || compareIds(id, current) > 0
}

export function putMessages(conversation: ConversationMessages, messages: Message[]): ConversationMessages {
  const byId = { ...conversation.byId }
  for (const message of messages) byId[message.id] = message
  const order = [...new Set([...conversation.order, ...messages.map((message) => message.id)])].sort(compareIds)
  return { ...conversation, byId, order }
}

export function removeMessage(conversation: ConversationMessages, id: string): ConversationMessages {
  if (!conversation.byId[id]) return conversation
  const byId = { ...conversation.byId }
  delete byId[id]
  return { ...conversation, byId, order: conversation.order.filter((held) => held !== id) }
}

export function withConversation(
  state: ChatData,
  conversationId: string,
  update: (conversation: ConversationMessages) => ConversationMessages,
): ChatData {
  const conversation = state.messages[conversationId] ?? emptyConversation
  return { ...state, messages: { ...state.messages, [conversationId]: update(conversation) } }
}

export function withChannel(state: ChatData, conversationId: string, update: (channel: Channel) => Channel): ChatData {
  const channel = state.channels[conversationId]
  if (!channel) return state
  return { ...state, channels: { ...state.channels, [conversationId]: update(channel) } }
}

const UNREAD_CALL_OUTCOMES = ['missed', 'busy']

// The server's rule: a call entry is unread only for the callee, and only when nobody answered it.
export function countsAsUnread(message: Message, me: string | null): boolean {
  return message.senderId !== me && (message.call === null || UNREAD_CALL_OUTCOMES.includes(message.call.outcome))
}

type LatestOnChannel = Pick<Channel, 'lastMessageId' | 'lastMessageAt' | 'latestMessageBody' | 'latestCall'>

export function latestOnChannel(message: Message): LatestOnChannel {
  return {
    lastMessageId: message.id,
    lastMessageAt: message.createdAt,
    latestMessageBody: message.content,
    latestCall: message.call
      ? { callerId: message.senderId, outcome: message.call.outcome, durationSeconds: message.call.durationSeconds }
      : null,
  }
}

// The server moves an archived chat back to the main list on every new message; a muted chat stays muted.
export function showOnChannel(channel: Channel, message: Message, countUnread: boolean): Channel {
  const latest = isNewerThan(message.id, channel.lastMessageId) ? latestOnChannel(message) : {}
  return {
    ...channel,
    ...latest,
    state: channel.state === 'archived' ? 'active' : channel.state,
    unreadCount: channel.unreadCount + (countUnread ? 1 : 0),
  }
}

export function historyLoaded(
  state: ChatData,
  conversationId: string,
  page: MessagePage,
  replace: boolean,
): ChatData {
  const messages = page.messages.map((dto) => toMessage(dto, 'saved'))
  const newestOnPage = messages.reduce<string | null>(
    (newest, message) => (isNewerThan(message.id, newest) ? message.id : newest),
    null,
  )
  return withConversation(state, conversationId, (conversation) => {
    // Unsaved sends, and messages that arrived after the page was read, are not on the page being replaced.
    const kept = replace
      ? putMessages(
          emptyConversation,
          Object.values(conversation.byId).filter(
            (message) => message.status !== 'saved' || isNewerThan(message.id, newestOnPage),
          ),
        )
      : conversation
    const merged = putMessages(
      kept,
      messages.map((message) => ({ ...message, correlationId: kept.byId[message.id]?.correlationId })),
    )
    return { ...merged, nextBefore: page.next_before, loaded: true }
  })
}

export function messageReceived(state: ChatData, notification: ChatMessageNotification): ChatData {
  if (state.messages[notification.conversationId]?.byId[notification.id]) return state

  const status = statusAfterProcessing(state.processed[notification.id]) ?? 'pending'
  const message = toMessage(notification, status)
  // Counted even in the open chat: only a mark-read, whose response carries the server's count, clears it.
  const countUnread = countsAsUnread(message, state.me)

  const next = withConversation(state, message.conversationId, (conversation) => putMessages(conversation, [message]))
  return withChannel(next, message.conversationId, (channel) => showOnChannel(channel, message, countUnread))
}

export function messageProcessed(state: ChatData, notification: MessageProcessedNotification): ChatData {
  const { messageId, conversationId, status, reason } = notification
  let next: ChatData = { ...state, processed: { ...state.processed, [messageId]: status } }

  const held = next.messages[conversationId]?.byId[messageId]
  if (held) {
    const updated: Message = {
      ...held,
      status: statusAfterProcessing(status)!,
      failureReason: status === 'persisted' ? undefined : (reason ?? undefined),
    }
    next = withConversation(next, conversationId, (conversation) => putMessages(conversation, [updated]))
  }

  // A failed send stays in the outbox so Retry can reuse its correlation id.
  if (status !== 'failed') {
    const outbox = Object.fromEntries(Object.entries(next.outbox).filter(([, entry]) => entry.messageId !== messageId))
    next = { ...next, outbox }
  }
  return next
}

export function readReceipt(state: ChatData, notification: ReadReceiptNotification): ChatData {
  const channel = state.channels[notification.conversationId]
  if (!channel || notification.readerId !== channel.peer.userId) return state
  return withChannel(state, channel.conversationId, (current) => ({
    ...current,
    peerLastReadMessageId: notification.lastReadMessageId,
  }))
}

export const EDIT_WINDOW_MS = 15 * 60 * 1000
export const REACTIONS = ['👍', '❤️', '😂', '😮', '😢', '🙏'] as const
export const DELETED_TEXT = 'This message was deleted'

// Every edit, delete and reaction mints a new revision id; ULID order says which one is newer.
export function messageUpdated(current: ChatData, notification: ChatMessageNotification): ChatData {
  const state = quoteUpdated(current, toMessage(notification, 'saved'))
  const held = state.messages[notification.conversationId]?.byId[notification.id]
  if (!held || !notification.revisionId) return state
  if (held.revisionId && compareIds(notification.revisionId, held.revisionId) <= 0) return state

  const updated: Message = { ...toMessage(notification, 'saved'), correlationId: held.correlationId }
  const next = withConversation(state, notification.conversationId, (conversation) =>
    putMessages(conversation, [updated]),
  )
  return withChannel(next, notification.conversationId, (channel) =>
    channel.lastMessageId === updated.id
      ? { ...channel, latestMessageBody: updated.isDeleted ? DELETED_TEXT : updated.content }
      : channel,
  )
}

export function canEditOrDelete(message: Message, me: string, now: number): boolean {
  return (
    message.senderId === me &&
    message.status === 'saved' &&
    !message.isDeleted &&
    now - Date.parse(message.createdAt) < EDIT_WINDOW_MS
  )
}

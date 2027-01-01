import type { HubErrorCode } from '../../api/hubClient.ts'
import type { SendMessageResult } from '../../api/types.ts'
import type { ChatData, Message, OutboxEntry } from '../../model.ts'
import {
  putMessages,
  removeMessage,
  showOnChannel,
  statusAfterProcessing,
  withChannel,
  withConversation,
} from './messages.ts'

// Only these mean the send may still go through; every other code is the server refusing it.
const RETRYABLE: readonly HubErrorCode[] = ['unavailable', 'disconnected', 'unknown', 'rate_limited']

function heldId(entry: OutboxEntry): string {
  return entry.messageId ?? entry.tempId
}

function withoutEntry(state: ChatData, correlationId: string): ChatData {
  const outbox = { ...state.outbox }
  delete outbox[correlationId]
  return { ...state, outbox }
}

function updateHeld(state: ChatData, entry: OutboxEntry, update: (message: Message) => Message): ChatData {
  const held = state.messages[entry.conversationId]?.byId[heldId(entry)]
  if (!held) return state
  return withConversation(state, entry.conversationId, (conversation) => putMessages(conversation, [update(held)]))
}

export function sendStarted(state: ChatData, entry: OutboxEntry): ChatData {
  const message: Message = {
    id: entry.tempId,
    conversationId: entry.conversationId,
    senderId: state.me ?? '',
    content: entry.content,
    repliedTo: entry.repliedTo,
    createdAt: new Date(entry.startedAt).toISOString(),
    revisionId: null,
    isEdited: false,
    isDeleted: false,
    reactions: [],
    call: null,
    status: 'sending',
    correlationId: entry.correlationId,
  }
  const next = withConversation(
    { ...state, outbox: { ...state.outbox, [entry.correlationId]: entry } },
    entry.conversationId,
    (conversation) => putMessages(conversation, [message]),
  )
  return withChannel(next, entry.conversationId, (channel) => showOnChannel(channel, message, false))
}

export function sendAccepted(state: ChatData, correlationId: string, result: SendMessageResult): ChatData {
  const entry = state.outbox[correlationId]
  if (!entry) return state
  const previousId = heldId(entry)
  const conversation = state.messages[entry.conversationId]
  const local = conversation?.byId[previousId]
  const echoed = conversation?.byId[result.messageId]
  const processed = state.processed[result.messageId]

  let next = state
  if (local && previousId !== result.messageId) {
    next = withConversation(next, entry.conversationId, (current) => removeMessage(current, previousId))
  }
  const base = echoed ?? local
  if (base) {
    const message: Message = {
      ...base,
      id: result.messageId,
      createdAt: echoed?.createdAt ?? result.createdAt,
      status: statusAfterProcessing(processed) ?? (echoed ? echoed.status : 'pending'),
      correlationId,
    }
    next = withConversation(next, entry.conversationId, (current) => putMessages(current, [message]))
    next = withChannel(next, entry.conversationId, (channel) =>
      channel.lastMessageId === previousId
        ? { ...channel, lastMessageId: message.id, lastMessageAt: message.createdAt }
        : channel,
    )
  }

  if (processed === 'persisted' || processed === 'rejected') return withoutEntry(next, correlationId)
  return { ...next, outbox: { ...next.outbox, [correlationId]: { ...entry, messageId: result.messageId } } }
}

export function sendFailed(state: ChatData, correlationId: string, code: HubErrorCode): ChatData {
  const entry = state.outbox[correlationId]
  if (!entry) return state
  if (RETRYABLE.includes(code)) {
    const failureReason = code === 'rate_limited' ? code : undefined
    return updateHeld(state, entry, (message) => ({ ...message, status: 'failed', failureReason }))
  }
  const next = updateHeld(state, entry, (message) => ({ ...message, status: 'rejected', failureReason: code }))
  return withoutEntry(next, correlationId)
}

export function retryStarted(state: ChatData, correlationId: string): ChatData {
  const entry = state.outbox[correlationId]
  if (!entry) return state
  let next = updateHeld(state, entry, (message) => ({ ...message, status: 'sending', failureReason: undefined }))
  if (entry.messageId) {
    const processed = { ...next.processed }
    delete processed[entry.messageId]
    next = { ...next, processed }
  }
  return next
}

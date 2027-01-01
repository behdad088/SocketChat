import type { SettingsNotification, SyncCheckpoint, SyncResponse } from '../../api/types.ts'
import type { ChatData, ConversationMessages, Message, OutboxEntry } from '../../model.ts'
import { compareIds, MIN_ULID } from '../../ulid.ts'
import { quoteUpdated } from './quotes.ts'
import {
  LOCAL_ID_PREFIX,
  putMessages,
  toMessage,
  withChannel,
  withConversation,
} from './messages.ts'

// Sends are resent automatically only this long; the hub keeps a correlation id for 30 minutes, so a resend never
// becomes a second message.
export const CORRELATION_WINDOW_MS = 10 * 60 * 1000

// A pending or failed message saved after the checkpoint passed its id comes back in neither list, so the
// checkpoint stays below every message still held as either.
function lastSeenId(conversation: ConversationMessages): string {
  const held = conversation.order.filter((id) => !id.startsWith(LOCAL_ID_PREFIX)).map((id) => conversation.byId[id])
  const oldestPending =
    held.find((message) => message.status === 'pending' || message.status === 'failed')?.id ?? null
  let seen = MIN_ULID
  for (const message of held) {
    if (oldestPending && compareIds(message.id, oldestPending) >= 0) break
    if (message.status === 'saved') seen = message.id
  }
  return seen
}

function lastSeenRevisionId(conversation: ConversationMessages): string | null {
  let newest: string | null = null
  for (const id of conversation.order) {
    const revision = conversation.byId[id].revisionId
    if (revision && (!newest || compareIds(revision, newest) > 0)) newest = revision
  }
  return newest
}

export function checkpoints(state: ChatData): SyncCheckpoint[] {
  return Object.entries(state.messages)
    .filter(([, conversation]) => conversation.loaded)
    .map(([conversationId, conversation]) => ({
      conversation_id: conversationId,
      last_seen_id: lastSeenId(conversation),
      last_seen_revision_id: lastSeenRevisionId(conversation),
    }))
}

// A saved copy replaces a pending one; between two saved copies the newer revision wins.
function merge(conversation: ConversationMessages, incoming: Message[]): ConversationMessages {
  const winners = incoming.filter((message) => {
    const held = conversation.byId[message.id]
    if (!held) return true
    if (message.status === 'pending') return false
    if (held.status !== 'saved') return true
    return !!message.revisionId && (!held.revisionId || compareIds(message.revisionId, held.revisionId) > 0)
  })
  return putMessages(
    conversation,
    winners.map((message) => ({ ...message, correlationId: conversation.byId[message.id]?.correlationId })),
  )
}

function removeConversation(state: ChatData, conversationId: string): ChatData {
  const messages = { ...state.messages }
  const channels = { ...state.channels }
  delete messages[conversationId]
  delete channels[conversationId]
  const outbox = Object.fromEntries(
    Object.entries(state.outbox).filter(([, entry]) => entry.conversationId !== conversationId),
  )
  return { ...state, messages, channels, outbox }
}

function withoutSavedSends(state: ChatData, saved: Message[]): ChatData {
  const ids = new Set(saved.map((message) => message.id))
  const outbox = Object.fromEntries(
    Object.entries(state.outbox).filter(([, entry]) => entry.messageId === null || !ids.has(entry.messageId)),
  )
  return { ...state, outbox }
}

export function synced(state: ChatData, response: SyncResponse): { state: ChatData; reload: string[] } {
  const reload: string[] = []
  let next = state
  for (const result of response.conversations) {
    const conversationId = result.conversation_id
    if (result.status === 'not_found') {
      next = removeConversation(next, conversationId)
      continue
    }
    const incoming = [
      ...(result.new_messages ?? []).map((dto) => toMessage(dto, 'saved')),
      ...(result.changed_messages ?? []).map((dto) => toMessage(dto, 'saved')),
      ...(result.pending_messages ?? []).map((dto) => toMessage(dto, 'pending')),
    ]
    next = withConversation(next, conversationId, (conversation) => merge(conversation, incoming))
    for (const message of incoming) if (message.status === 'saved') next = quoteUpdated(next, message)
    next = withoutSavedSends(next, incoming.filter((message) => message.status === 'saved'))
    // The server leaves it out while either side has read receipts off, so an absent one clears the ✓✓.
    const peerRead = result.peer_last_read_message_id ?? null
    next = withChannel(next, conversationId, (channel) => ({ ...channel, peerLastReadMessageId: peerRead }))
    if (result.is_complete === false) reload.push(conversationId)
  }
  return { state: next, reload }
}

function isUnconfirmed(entry: OutboxEntry): boolean {
  return entry.messageId === null
}

// A send refused for its rate was never reserved, so resending it would be charged again; it waits for Retry.
export function unconfirmedSends(state: ChatData, now: number): OutboxEntry[] {
  return Object.values(state.outbox).filter(
    (entry) =>
      isUnconfirmed(entry) &&
      now - entry.startedAt < CORRELATION_WINDOW_MS &&
      state.messages[entry.conversationId]?.byId[entry.tempId]?.failureReason !== 'rate_limited',
  )
}

export function expireOldSends(state: ChatData, now: number): ChatData {
  let next = state
  for (const entry of Object.values(state.outbox)) {
    if (!isUnconfirmed(entry) || now - entry.startedAt < CORRELATION_WINDOW_MS) continue
    const held = next.messages[entry.conversationId]?.byId[entry.tempId]
    if (!held || held.status === 'failed') continue
    next = withConversation(next, entry.conversationId, (conversation) =>
      putMessages(conversation, [{ ...held, status: 'failed' }]),
    )
  }
  return next
}

export function settingsUpdated(state: ChatData, notification: SettingsNotification): ChatData {
  return { ...state, readReceipts: notification.readReceipts }
}

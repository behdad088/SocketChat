// REST bodies (snake_case) and hub payloads (camelCase), field for field from Chat.API.
import type { ChannelState } from '../model.ts'

export interface PeerDto {
  user_id: string
  username: string | null
  display_name: string
  profile_picture: string | null
  is_deleted: boolean
  is_online: boolean
  last_online: string | null
}

export interface ChannelItemDto {
  conversation_id: string
  peer: PeerDto
  state: ChannelState
  is_pinned: boolean
  last_read_message_id: string | null
  last_message_id: string | null
  last_message_at: string | null
  latest_message_body: string | null
  unread_count: number
  peer_last_read_message_id: string | null
  latest_call: LatestCallDto | null
}

export type MessageKind = 'text' | 'call'

export interface CallDto {
  call_id: string
  outcome: string
  duration_seconds: number | null
}

export interface LatestCallDto {
  caller_id: string
  outcome: string
  duration_seconds: number | null
}

export interface ChannelPage {
  items: ChannelItemDto[]
  next_cursor: string | null
}

export interface ChannelStateDto {
  conversation_id: string
  peer_user_id: string
  state: ChannelState
  is_pinned: boolean
  last_read_message_id: string | null
  unread_count: number
  peer_last_read_message_id: string | null
}

export interface ReactionDto {
  user_id: string
  emoji: string
  created_at: string
}

export interface MessageDto {
  id: string
  revision_id: string | null
  conversation_id: string
  sender_id: string
  content: string
  replied_to: string | null
  reactions: ReactionDto[]
  created_at: string
  updated_at: string | null
  is_edited: boolean
  is_deleted: boolean
  deleted_at: string | null
  kind: MessageKind
  call?: CallDto
}

export interface MessagePage {
  messages: MessageDto[]
  next_before: string | null
}

export interface PendingMessageDto {
  id: string
  conversation_id: string
  sender_id: string
  content: string
  replied_to: string | null
  created_at: string
  kind: MessageKind
  call?: CallDto
}

export interface UserLookupDto {
  user_id: string
  display_name: string
  username: string
}

export interface SettingsDto {
  read_receipts: boolean
}

export interface SyncCheckpoint {
  conversation_id: string
  last_seen_id: string
  last_seen_revision_id: string | null
}

export interface SyncConversationDto {
  conversation_id: string
  status: 'ok' | 'not_found'
  new_messages?: MessageDto[]
  changed_messages?: MessageDto[]
  pending_messages?: PendingMessageDto[]
  is_complete?: boolean
  peer_last_read_message_id?: string
}

export interface SyncResponse {
  conversations: SyncConversationDto[]
}

export interface ReactionNotification {
  userId: string
  emoji: string
  createdAt: string
}

export interface ChatMessageNotification {
  id: string
  revisionId: string | null
  conversationId: string
  senderId: string
  content: string
  repliedTo: string | null
  reactions: ReactionNotification[]
  createdAt: string
  updatedAt: string | null
  isEdited: boolean
  isDeleted: boolean
  deletedAt: string | null
  kind: MessageKind
  call?: CallNotification | null
}

export interface CallNotification {
  callId: string
  outcome: string
  durationSeconds: number | null
}

export interface MessageProcessedNotification {
  messageId: string
  conversationId: string
  status: 'persisted' | 'rejected' | 'failed'
  reason: string | null
}

export interface ChannelUpdatedNotification {
  conversationId: string
  peerUserId: string
  state: ChannelState
  isPinned: boolean
  lastReadMessageId: string | null
  unreadCount: number
}

export interface PresenceNotification {
  userId: string
  isOnline: boolean
  lastOnline: string | null
}

export interface ReadReceiptNotification {
  conversationId: string
  readerId: string
  lastReadMessageId: string | null
}

export interface SettingsNotification {
  readReceipts: boolean
}

export interface TypingNotification {
  conversationId: string
  userId: string
  isTyping: boolean
}

export interface TypingRequest {
  conversationId: string
  isTyping: boolean
}

export interface SendMessageRequest {
  conversationId: string
  content: string
  repliedTo: string | null
  correlationId: string
}

export interface SendMessageResult {
  messageId: string
  createdAt: string
}

export interface EditMessageRequest {
  conversationId: string
  messageId: string
  content: string
}

export interface DeleteMessageRequest {
  conversationId: string
  messageId: string
}

export interface SetReactionRequest {
  conversationId: string
  messageId: string
  emoji: string
}

export interface RemoveReactionRequest {
  conversationId: string
  messageId: string
}

export type CallSignalType = 'offer' | 'answer' | 'candidate'

export interface IncomingCallNotification {
  callId: string
  conversationId: string
  callerId: string
}

export interface CallAcceptedNotification {
  callId: string
}

export interface CallSignalNotification {
  callId: string
  type: CallSignalType
  payload: string
}

export interface CallUpdatedNotification {
  callId: string
  state: 'ringing' | 'connecting' | 'connected' | 'reconnecting'
}

export interface CallEndedNotification {
  callId: string
  outcome: string
  durationSeconds: number | null
}

export interface StartCallRequest {
  conversationId: string
}

export interface StartCallResult {
  callId: string
  calleeReachable: boolean
}

export interface CallRequest {
  callId: string
}

export interface CallSignalRequest {
  callId: string
  type: CallSignalType
  payload: string
}

export interface CallConnectedRequest {
  callId: string
  relayed: boolean
}

export interface IceServerDto {
  urls: string[]
  username?: string
  credential?: string
}

export interface IceServersDto {
  ice_servers: IceServerDto[]
  expires_at: string
}

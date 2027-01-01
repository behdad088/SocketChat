import { vi } from 'vitest'
import type { ChatHub } from '../chat/api/hubClient.ts'
import type { CallController } from '../chat/call/callController.ts'
import type { ChannelItemDto, ChatMessageNotification, MessageDto } from '../chat/api/types.ts'
import { emptyChatData, type ActiveCall, type ChatData } from '../chat/model.ts'
import { useChatStore } from '../chat/store/chatStore.ts'

export function channelDto(overrides: Partial<ChannelItemDto> & { conversation_id: string }): ChannelItemDto {
  return {
    peer: {
      user_id: `peer-${overrides.conversation_id}`,
      username: 'test',
      display_name: 'Test User',
      profile_picture: null,
      is_deleted: false,
      is_online: false,
      last_online: null,
    },
    state: 'active',
    is_pinned: false,
    last_read_message_id: null,
    last_message_id: '01JQ0000000000000000000001',
    last_message_at: '2026-12-30T10:00:00Z',
    latest_message_body: 'Hello',
    unread_count: 0,
    peer_last_read_message_id: null,
    latest_call: null,
    ...overrides,
  }
}

export function messageId(n: number): string {
  return `01JQ${String(n).padStart(22, '0')}`
}

export function messageDto(n: number, overrides: Partial<MessageDto> = {}): MessageDto {
  return {
    id: messageId(n),
    revision_id: null,
    conversation_id: 'C1',
    sender_id: 'peer-C1',
    content: `Message ${n}`,
    replied_to: null,
    reactions: [],
    created_at: `2026-12-30T10:00:${String(n % 60).padStart(2, '0')}Z`,
    updated_at: null,
    is_edited: false,
    is_deleted: false,
    deleted_at: null,
    kind: 'text',
    ...overrides,
  }
}

export function received(n: number, overrides: Partial<ChatMessageNotification> = {}): ChatMessageNotification {
  return {
    id: messageId(n),
    revisionId: null,
    conversationId: 'C1',
    senderId: 'peer-C1',
    content: `Message ${n}`,
    repliedTo: null,
    reactions: [],
    createdAt: `2026-12-30T10:00:${String(n % 60).padStart(2, '0')}Z`,
    updatedAt: null,
    isEdited: false,
    isDeleted: false,
    deletedAt: null,
    kind: 'text',
    ...overrides,
  }
}

export function seedChat(overrides: Partial<ChatData> = {}): void {
  useChatStore.setState({ ...emptyChatData, me: 'me', connection: 'connected', ...overrides })
}

export function callHubMethods(): Pick<
  ChatHub,
  | 'startCall'
  | 'callRinging'
  | 'acceptCall'
  | 'declineCall'
  | 'endCall'
  | 'endCallOnExit'
  | 'callSignal'
  | 'callConnected'
  | 'rejoinCall'
> {
  return {
    startCall: vi.fn().mockResolvedValue({ callId: 'CALL1', calleeReachable: true }),
    callRinging: vi.fn().mockResolvedValue(undefined),
    acceptCall: vi.fn().mockResolvedValue(undefined),
    declineCall: vi.fn().mockResolvedValue(undefined),
    endCall: vi.fn().mockResolvedValue(undefined),
    endCallOnExit: vi.fn().mockResolvedValue(undefined),
    callSignal: vi.fn().mockResolvedValue(undefined),
    callConnected: vi.fn().mockResolvedValue(undefined),
    rejoinCall: vi.fn().mockResolvedValue(undefined),
  }
}

export function activeCall(overrides: Partial<ActiveCall> = {}): ActiveCall {
  return {
    callId: 'CALL1',
    conversationId: 'C1',
    peerId: 'peer-C1',
    direction: 'outgoing',
    phase: 'connected',
    bound: true,
    calleeReachable: true,
    reconnecting: false,
    muted: false,
    connectedAt: 0,
    outcome: null,
    durationSeconds: null,
    problem: null,
    ...overrides,
  }
}

export function fakeCallController(): CallController {
  return {
    startCall: vi.fn().mockResolvedValue(undefined),
    accept: vi.fn().mockResolvedValue(undefined),
    decline: vi.fn().mockResolvedValue(undefined),
    end: vi.fn(),
    setMuted: vi.fn(),
    incomingCall: vi.fn(),
    callAccepted: vi.fn(),
    callSignal: vi.fn(),
    callUpdated: vi.fn(),
    callEnded: vi.fn(),
    reconnected: vi.fn(),
    exit: vi.fn(),
    dispose: vi.fn(),
  }
}

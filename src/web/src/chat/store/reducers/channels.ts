import type {
  ChannelItemDto,
  ChannelPage,
  ChannelStateDto,
  ChannelUpdatedNotification,
  PresenceNotification,
} from '../../api/types.ts'
import type { Channel, ChatData } from '../../model.ts'
import { countsAsUnread, isNewerThan, latestOnChannel, LOCAL_ID_PREFIX } from './messages.ts'

export type ChatListName = 'active' | 'archived'

export function toChannel(dto: ChannelItemDto): Channel {
  return {
    conversationId: dto.conversation_id,
    peer: {
      userId: dto.peer.user_id,
      displayName: dto.peer.display_name,
      isDeleted: dto.peer.is_deleted,
      isOnline: dto.peer.is_online,
      lastOnline: dto.peer.last_online,
    },
    state: dto.state,
    isPinned: dto.is_pinned,
    unreadCount: dto.unread_count,
    lastReadMessageId: dto.last_read_message_id,
    peerLastReadMessageId: dto.peer_last_read_message_id,
    lastMessageId: dto.last_message_id,
    lastMessageAt: dto.last_message_at,
    latestMessageBody: dto.latest_message_body,
    latestCall: dto.latest_call
      ? {
          callerId: dto.latest_call.caller_id,
          outcome: dto.latest_call.outcome,
          durationSeconds: dto.latest_call.duration_seconds,
        }
      : null,
  }
}

export function belongsTo(channel: Channel, list: ChatListName): boolean {
  return (channel.state === 'archived') === (list === 'archived')
}

// Replacing drops the list's rows that fell off the first page, but not a chat whose messages are held.
export function channelsLoaded(
  state: ChatData,
  list: ChatListName,
  page: ChannelPage,
  replace: boolean,
): ChatData {
  const kept = replace
    ? Object.fromEntries(
        Object.entries(state.channels).filter(
          ([id, channel]) => !belongsTo(channel, list) || id === state.openConversationId || id in state.messages,
        ),
      )
    : state.channels
  const loaded = Object.fromEntries(page.items.map((dto) => [dto.conversation_id, toChannel(dto)]))

  return {
    ...state,
    channels: { ...kept, ...loaded },
    lists: { ...state.lists, [list]: { nextCursor: page.next_cursor, loaded: true, failed: false } },
  }
}

export function listLoadFailed(state: ChatData, list: ChatListName): ChatData {
  return { ...state, lists: { ...state.lists, [list]: { ...state.lists[list], failed: true } } }
}

// Messages that arrived before the channel was known may not be saved yet, so the server's row can lag behind them.
export function channelLoaded(state: ChatData, dto: ChannelItemDto): ChatData {
  let channel = toChannel(dto)
  const held = state.messages[dto.conversation_id]
  const unsaved = held
    ? held.order
        .filter((id) => !id.startsWith(LOCAL_ID_PREFIX) && isNewerThan(id, dto.last_message_id))
        .map((id) => held.byId[id])
        .filter((message) => message.status !== 'rejected')
    : []
  const newest = unsaved.at(-1)
  if (newest) {
    const unread = unsaved.filter((message) => countsAsUnread(message, state.me)).length
    channel = { ...channel, ...latestOnChannel(newest), unreadCount: channel.unreadCount + unread }
  }
  return { ...state, channels: { ...state.channels, [dto.conversation_id]: channel } }
}

export function channelStateChanged(
  state: ChatData,
  change: ChannelStateDto | ChannelUpdatedNotification,
): ChatData {
  const update =
    'conversation_id' in change
      ? {
          conversationId: change.conversation_id,
          state: change.state,
          isPinned: change.is_pinned,
          unreadCount: change.unread_count,
          lastReadMessageId: change.last_read_message_id,
          peerLastReadMessageId: change.peer_last_read_message_id,
        }
      : {
          conversationId: change.conversationId,
          state: change.state,
          isPinned: change.isPinned,
          unreadCount: change.unreadCount,
          lastReadMessageId: change.lastReadMessageId,
        }

  const channel = state.channels[update.conversationId]
  if (!channel) return state
  return { ...state, channels: { ...state.channels, [channel.conversationId]: { ...channel, ...update } } }
}

export function presenceChanged(state: ChatData, presence: PresenceNotification): ChatData {
  let changed = false
  const channels = Object.fromEntries(
    Object.entries(state.channels).map(([id, channel]) => {
      if (channel.peer.userId !== presence.userId) return [id, channel]
      changed = true
      const peer = { ...channel.peer, isOnline: presence.isOnline, lastOnline: presence.lastOnline }
      return [id, { ...channel, peer }]
    }),
  )
  return changed ? { ...state, channels } : state
}

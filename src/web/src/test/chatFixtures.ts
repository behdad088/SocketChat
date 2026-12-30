import type { ChannelItemDto } from '../chat/api/types.ts'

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
    ...overrides,
  }
}

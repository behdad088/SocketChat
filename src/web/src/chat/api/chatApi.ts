import { authFetch } from '../../auth/api/authFetch.ts'
import type { ChannelState } from '../model.ts'
import type {
  ChannelItemDto,
  ChannelPage,
  ChannelStateDto,
  IceServersDto,
  MessageDto,
  MessagePage,
  SettingsDto,
  SyncCheckpoint,
  SyncResponse,
  UserLookupDto,
} from './types.ts'

const BASE = '/v1/chat'

export class ChatApiError extends Error {
  readonly status: number

  constructor(status: number) {
    super(`Chat API answered ${status}`)
    this.name = 'ChatApiError'
    this.status = status
  }
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers)
  if (init.body) headers.set('Content-Type', 'application/json')
  const response = await authFetch(`${BASE}${path}`, { ...init, headers })
  if (!response.ok) throw new ChatApiError(response.status)
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

async function orNullOn404<T>(call: Promise<T>): Promise<T | null> {
  try {
    return await call
  } catch (error) {
    if (error instanceof ChatApiError && error.status === 404) return null
    throw error
  }
}

function query(params: Record<string, string | null>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) if (value !== null) search.set(key, value)
  const text = search.toString()
  return text ? `?${text}` : ''
}

export const chatApi = {
  listChannels(archived: boolean, cursor: string | null): Promise<ChannelPage> {
    return request(`/channels${query({ archived: archived ? 'true' : null, cursor })}`)
  },

  getConversation(conversationId: string): Promise<ChannelItemDto | null> {
    return orNullOn404(request(`/conversations/${encodeURIComponent(conversationId)}`))
  },

  getMessage(messageId: string): Promise<MessageDto | null> {
    return orNullOn404(request(`/messages/${encodeURIComponent(messageId)}`))
  },

  getMessages(conversationId: string, before: string | null, limit?: number): Promise<MessagePage> {
    const params = { before, limit: limit === undefined ? null : String(limit) }
    return request(`/conversations/${encodeURIComponent(conversationId)}/messages${query(params)}`)
  },

  async startConversation(recipientId: string): Promise<string> {
    const body = await request<{ id: string }>('/conversations', {
      method: 'POST',
      body: JSON.stringify({ recipient_id: recipientId }),
    })
    return body.id
  },

  findUserByEmail(email: string): Promise<UserLookupDto | null> {
    return orNullOn404(request(`/users${query({ email })}`))
  },

  setChannelPreferences(
    peerUserId: string,
    change: { state?: ChannelState; is_pinned?: boolean },
  ): Promise<ChannelStateDto> {
    return request(`/channels/${encodeURIComponent(peerUserId)}`, {
      method: 'PATCH',
      body: JSON.stringify(change),
    })
  },

  markRead(peerUserId: string, messageId: string): Promise<ChannelStateDto> {
    return request(`/channels/${encodeURIComponent(peerUserId)}/read`, {
      method: 'POST',
      body: JSON.stringify({ message_id: messageId }),
    })
  },

  sync(checkpoints: SyncCheckpoint[]): Promise<SyncResponse> {
    return request('/sync', { method: 'POST', body: JSON.stringify({ conversations: checkpoints }) })
  },

  getSettings(): Promise<SettingsDto> {
    return request('/settings')
  },

  updateSettings(readReceipts: boolean): Promise<SettingsDto> {
    return request('/settings', { method: 'PUT', body: JSON.stringify({ read_receipts: readReceipts }) })
  },

  getIceServers(): Promise<IceServersDto | null> {
    return orNullOn404(request('/calls/ice-servers'))
  },
}

export type ChatApi = typeof chatApi

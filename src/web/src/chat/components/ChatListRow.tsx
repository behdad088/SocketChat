import { Link } from 'react-router-dom'
import { callText } from '../call/callText.ts'
import { formatListTime } from '../format.ts'
import type { Channel } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import Avatar from './Avatar.tsx'
import RowMenu from './RowMenu.tsx'

interface ChatListRowProps {
  channel: Channel
  active: boolean
  now: Date
}

function ChatListRow({ channel, active, now }: ChatListRowProps) {
  const { peer } = channel
  const muted = channel.state === 'muted'
  const name = peer.isDeleted ? 'Deleted user' : peer.displayName
  // The open chat's count clears when it is marked read; showing it meanwhile would only flicker.
  const unread = active ? 0 : channel.unreadCount
  const typing = useChatStore((store) => store.peerTyping[channel.conversationId] === true && !peer.isDeleted)
  const me = useChatStore((store) => store.me)
  const call = channel.latestCall ? callText(channel.latestCall, channel.latestCall.callerId === me) : null

  return (
    <li className={`chat-row${active ? ' chat-row--active' : ''}`}>
      <Link className="chat-row-link" to={`/c/${channel.conversationId}`} aria-current={active ? 'page' : undefined}>
        <Avatar name={name} seed={peer.userId} online={peer.isOnline && !peer.isDeleted} />
        <span className="chat-row-body">
          <span className="chat-row-top">
            <span className="chat-row-name">{name}</span>
            {channel.lastMessageAt && (
              <span className={`chat-row-time${unread > 0 && !muted ? ' chat-row-time--unread' : ''}`}>
                {formatListTime(channel.lastMessageAt, now)}
              </span>
            )}
          </span>
          <span className="chat-row-bottom">
            {typing ? (
              <span className="chat-row-preview chat-row-preview--typing">typing…</span>
            ) : call ? (
              <span className={`chat-row-preview${call.missed ? ' chat-row-preview--missed' : ''}`}>{call.text}</span>
            ) : (
              <span className="chat-row-preview">{channel.latestMessageBody ?? ''}</span>
            )}
            {muted && <span aria-label="Muted">🔕</span>}
            {channel.isPinned && <span aria-label="Pinned">📌</span>}
            {unread > 0 && (
              <span className={`chat-badge${muted ? ' chat-badge--muted' : ''}`} aria-label={`${unread} unread`}>
                {unread}
              </span>
            )}
          </span>
        </span>
      </Link>
      <RowMenu channel={channel} />
    </li>
  )
}

export default ChatListRow

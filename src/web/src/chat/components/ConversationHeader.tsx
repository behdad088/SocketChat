import { Link } from 'react-router-dom'
import { formatLastSeen } from '../format.ts'
import type { Channel } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import Avatar from './Avatar.tsx'

function ConversationHeader({ channel }: { channel: Channel }) {
  const { peer } = channel
  const name = peer.isDeleted ? 'Deleted user' : peer.displayName
  const typing = useChatStore((store) => store.peerTyping[channel.conversationId] === true && !peer.isDeleted)
  const status = peer.isDeleted ? '' : peer.isOnline ? 'online' : formatLastSeen(peer.lastOnline, new Date())

  return (
    <header className="chat-conversation-header">
      <Link to="/" className="chat-icon-button chat-back" aria-label="Back to chats">
        ←
      </Link>
      <Avatar name={name} seed={peer.userId} />
      <div className="chat-conversation-title">
        <h2>{name}</h2>
        {typing ? <p className="chat-typing">typing…</p> : status && <p>{status}</p>}
      </div>
    </header>
  )
}

export default ConversationHeader

import { useEffect, useState } from 'react'
import type { Message } from '../model.ts'
import { useParams } from 'react-router-dom'
import { useChatStore } from '../store/chatStore.ts'
import { useTypingSignal } from '../typing/useTypingSignal.ts'
import Composer from './Composer.tsx'
import ConversationHeader from './ConversationHeader.tsx'
import MessageList from './MessageList.tsx'

type LoadState = 'loading' | 'missing' | 'failed'

function OpenConversation({ conversationId }: { conversationId: string }) {
  const me = useChatStore((store) => store.me)
  const channel = useChatStore((store) => store.channels[conversationId])
  const historyLoaded = useChatStore((store) => store.messages[conversationId]?.loaded ?? false)
  const connected = useChatStore((store) => store.connection === 'connected')
  const { loadConversation, loadHistory, send } = useChatStore.getState()
  const typing = useTypingSignal(conversationId)
  const [channelState, setChannelState] = useState<LoadState>('loading')
  const [historyFailed, setHistoryFailed] = useState(false)
  const [attempt, setAttempt] = useState(0)
  const [replyTo, setReplyTo] = useState<Message | null>(null)

  const hasChannel = channel !== undefined
  useEffect(() => {
    if (!me || hasChannel) return
    let current = true
    loadConversation(conversationId)
      .then((found) => current && !found && setChannelState('missing'))
      .catch(() => current && setChannelState('failed'))
    return () => {
      current = false
    }
  }, [me, hasChannel, conversationId, loadConversation, attempt])

  useEffect(() => {
    if (!me || !hasChannel || historyLoaded) return
    let current = true
    loadHistory(conversationId, false).catch(() => current && setHistoryFailed(true))
    return () => {
      current = false
    }
  }, [me, hasChannel, historyLoaded, conversationId, loadHistory, attempt])

  const tryAgain = () => {
    setChannelState('loading')
    setHistoryFailed(false)
    setAttempt((value) => value + 1)
  }

  if (!channel) {
    return (
      <div className="chat-empty">
        {channelState === 'missing' && <p>This chat doesn't exist</p>}
        {channelState === 'failed' && <LoadFailed onRetry={tryAgain} />}
      </div>
    )
  }

  return (
    <section className="chat-conversation" aria-label={`Chat with ${channel.peer.displayName}`}>
      <ConversationHeader channel={channel} />
      {historyFailed ? (
        <div className="chat-empty">
          <LoadFailed onRetry={tryAgain} />
        </div>
      ) : (
        <MessageList conversationId={conversationId} onReply={setReplyTo} />
      )}
      <Composer
        disabled={!connected || channel.peer.isDeleted}
        onTextChange={typing.input}
        replyTo={replyTo}
        onCancelReply={() => setReplyTo(null)}
        onSend={(content) => {
          void send(conversationId, content, replyTo?.id ?? null)
          setReplyTo(null)
        }}
      />
    </section>
  )
}

function LoadFailed({ onRetry }: { onRetry(): void }) {
  return (
    <p role="alert">
      Couldn't load this chat.{' '}
      <button type="button" className="chat-link-button" onClick={onRetry}>
        Retry
      </button>
    </p>
  )
}

function Conversation() {
  const { conversationId = '' } = useParams()
  return <OpenConversation key={conversationId} conversationId={conversationId} />
}

export default Conversation

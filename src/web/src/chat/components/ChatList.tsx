import { useEffect, useMemo, useRef, useState } from 'react'
import { useShallow } from 'zustand/react/shallow'
import { useChatStore } from '../store/chatStore.ts'
import type { ChatListName } from '../store/reducers/channels.ts'
import { selectChatList } from '../store/selectors.ts'
import ChatListRow from './ChatListRow.tsx'

const MINUTE_MS = 60_000

function useNow(): Date {
  const [now, setNow] = useState(() => new Date())
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), MINUTE_MS)
    return () => window.clearInterval(timer)
  }, [])
  return now
}

function ChatList({ filter }: { filter: string }) {
  const [list, setList] = useState<ChatListName>('active')
  const rows = useChatStore(useShallow((store) => selectChatList(store, list, filter)))
  const archivedCount = useChatStore(
    useShallow((store) => (store.lists.archived.loaded ? selectChatList(store, 'archived', '').length : null)),
  )
  const page = useChatStore((store) => store.lists[list])
  const openConversationId = useChatStore((store) => store.openConversationId)
  const loadList = useChatStore((store) => store.loadList)
  const now = useNow()
  const sentinel = useRef<HTMLLIElement>(null)

  useEffect(() => {
    if (list === 'archived' && !page.loaded && !page.failed) loadList('archived', false).catch(() => {})
  }, [list, page.loaded, page.failed, loadList])

  const hasMore = page.loaded && page.nextCursor !== null && !page.failed
  useEffect(() => {
    const target = sentinel.current
    if (!hasMore || !target || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadList(list, true).catch(() => {})
    })
    observer.observe(target)
    return () => observer.disconnect()
  }, [hasMore, list, loadList, rows.length])

  const retry = () => loadList(list, page.loaded).catch(() => {})
  const archivedLabel = useMemo(
    () => (archivedCount === null ? 'Archived' : `Archived (${archivedCount})`),
    [archivedCount],
  )

  return (
    <div className="chat-list">
      {list === 'archived' ? (
        <button type="button" className="chat-list-folder" onClick={() => setList('active')}>
          ← Archived
        </button>
      ) : (
        !filter && (
          <button type="button" className="chat-list-folder" onClick={() => setList('archived')}>
            🗄 {archivedLabel}
          </button>
        )
      )}
      <ul className="chat-list-rows">
        {rows.map((channel) => (
          <ChatListRow
            key={channel.conversationId}
            channel={channel}
            active={channel.conversationId === openConversationId}
            now={now}
          />
        ))}
        {hasMore && <li ref={sentinel} className="chat-list-more" aria-hidden="true" />}
      </ul>
      {page.failed && (
        <p className="chat-list-note" role="alert">
          Couldn't load chats.{' '}
          <button type="button" className="chat-link-button" onClick={() => void retry()}>
            Retry
          </button>
        </p>
      )}
      {page.loaded && !page.failed && rows.length === 0 && (
        <p className="chat-list-note">
          {filter
            ? 'No chats match.'
            : list === 'archived'
              ? 'No archived chats.'
              : 'No chats yet. Type an email above to start one.'}
        </p>
      )}
    </div>
  )
}

export default ChatList

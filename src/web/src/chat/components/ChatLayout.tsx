import { useEffect } from 'react'
import { Outlet, useMatch } from 'react-router-dom'
import { useAuth } from '../../auth/AuthContext.tsx'
import { chatApi } from '../api/chatApi.ts'
import { createChatHub } from '../api/hubClient.ts'
import { startChatSession } from '../session/chatSession.ts'
import { useChatStore } from '../store/chatStore.ts'
import ChatMenu from './ChatMenu.tsx'
import ConnectionBanner from './ConnectionBanner.tsx'
import '../chat.css'

function ChatLayout() {
  const { userId } = useAuth()
  const inConversation = useMatch('/c/:conversationId') !== null

  useEffect(() => {
    if (!userId) return
    const session = startChatSession({ api: chatApi, createHub: createChatHub, me: userId })
    return () => {
      void session.stop()
      useChatStore.getState().reset()
    }
  }, [userId])

  return (
    <div className={`chat-layout${inConversation ? ' chat-layout--conversation' : ''}`}>
      <aside className="chat-sidebar">
        <header className="chat-sidebar-header">
          <h1>Chats</h1>
          <ChatMenu />
        </header>
        <ConnectionBanner />
      </aside>
      <main className="chat-main">
        <Outlet />
      </main>
    </div>
  )
}

export default ChatLayout

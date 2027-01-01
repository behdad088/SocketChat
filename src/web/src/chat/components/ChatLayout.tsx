import { useEffect, useState } from 'react'
import { useMatch } from 'react-router-dom'
import { useAuth } from '../../auth/AuthContext.tsx'
import { chatApi } from '../api/chatApi.ts'
import { createChatHub } from '../api/hubClient.ts'
import { startChatSession } from '../session/chatSession.ts'
import { useChatStore } from '../store/chatStore.ts'
import CallReturnBar from './CallReturnBar.tsx'
import ChatList from './ChatList.tsx'
import ChatMain from './ChatMain.tsx'
import SettingsMenu from './SettingsMenu.tsx'
import ConnectionBanner from './ConnectionBanner.tsx'
import IncomingCallView from './IncomingCallView.tsx'
import NewChatSearch from './NewChatSearch.tsx'
import '../chat.css'

function ChatLayout() {
  const { userId } = useAuth()
  const openConversationId = useMatch('/c/:conversationId')?.params.conversationId ?? null
  const [filter, setFilter] = useState('')

  useEffect(() => {
    if (!userId) return
    const session = startChatSession({ api: chatApi, createHub: createChatHub, me: userId })
    return () => {
      void session.stop()
      useChatStore.getState().reset()
    }
  }, [userId])

  useEffect(() => {
    useChatStore.getState().setOpenConversation(openConversationId)
  }, [openConversationId, userId])

  return (
    <div className={`chat-layout${openConversationId ? ' chat-layout--conversation' : ''}`}>
      <aside className="chat-sidebar">
        <CallReturnBar />
        <header className="chat-sidebar-header">
          <h1>Chats</h1>
          <SettingsMenu />
        </header>
        <ConnectionBanner />
        <NewChatSearch filter={filter} onFilterChange={setFilter} />
        <ChatList filter={filter} />
      </aside>
      <ChatMain />
      <IncomingCallView />
    </div>
  )
}

export default ChatLayout

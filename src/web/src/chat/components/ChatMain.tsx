import { Outlet } from 'react-router-dom'
import CallPanel from './CallPanel.tsx'

function ChatMain() {
  return (
    <main className="chat-main">
      <CallPanel />
      <Outlet />
    </main>
  )
}

export default ChatMain

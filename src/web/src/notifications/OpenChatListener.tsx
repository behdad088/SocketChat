import { useEffect } from 'react'
import { useNavigate } from 'react-router-dom'

interface OpenChatMessage {
  type: 'open-chat'
  url: string
}

function isOpenChat(data: unknown): data is OpenChatMessage {
  const message = data as Partial<OpenChatMessage> | null
  return message?.type === 'open-chat' && typeof message.url === 'string'
}

// A path inside the app only: "//host" would leave it.
function isAppPath(url: string): boolean {
  return url.startsWith('/') && !url.startsWith('//')
}

/** Opens the chat a clicked notification points at, posted by the service worker in public/sw.js. */
function OpenChatListener() {
  const navigate = useNavigate()

  useEffect(() => {
    const worker = navigator.serviceWorker
    if (!worker) return
    const onMessage = (event: MessageEvent) => {
      if (isOpenChat(event.data) && isAppPath(event.data.url)) navigate(event.data.url)
    }
    worker.addEventListener('message', onMessage)
    // Until DOMContentLoaded the worker's messages are queued, and unlike setting onmessage, adding a listener
    // doesn't release them.
    worker.startMessages()
    return () => worker.removeEventListener('message', onMessage)
  }, [navigate])

  return null
}

export default OpenChatListener

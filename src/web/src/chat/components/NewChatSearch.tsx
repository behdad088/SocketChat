import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useChatStore } from '../store/chatStore.ts'
import { isEmailAddress } from '../store/selectors.ts'

interface NewChatSearchProps {
  filter: string
  onFilterChange(filter: string): void
}

type Outcome = 'working' | 'not_found' | 'self' | 'too_many_lookups' | 'too_many_chats' | 'error'

const MESSAGES: Record<Exclude<Outcome, 'working'>, string> = {
  not_found: 'No SocketChat account with that email',
  self: "That's you",
  too_many_lookups: 'Too many lookups. Try again in a few minutes.',
  too_many_chats: "You've started a lot of new chats today. Try again later.",
  error: "Couldn't start the chat. Try again.",
}

function NewChatSearch({ filter, onFilterChange }: NewChatSearchProps) {
  const startChatByEmail = useChatStore((store) => store.startChatByEmail)
  const navigate = useNavigate()
  const [result, setResult] = useState<{ email: string; outcome: Outcome } | null>(null)

  const email = filter.trim()
  const showStart = isEmailAddress(email)
  const outcome = result?.email === email ? result.outcome : null

  const start = async () => {
    setResult({ email, outcome: 'working' })
    try {
      const started = await startChatByEmail(email)
      if (started.outcome === 'started') {
        setResult(null)
        onFilterChange('')
        navigate(`/c/${started.conversationId}`)
      } else if (started.outcome === 'cancelled') {
        setResult(null)
      } else {
        setResult({ email, outcome: started.outcome })
      }
    } catch {
      setResult({ email, outcome: 'error' })
    }
  }

  return (
    <div className="chat-search">
      <input
        type="search"
        className="chat-search-input"
        placeholder="Search chats or start one by email"
        aria-label="Search chats or start one by email"
        value={filter}
        onChange={(event) => onFilterChange(event.target.value)}
      />
      {showStart && (
        <div className="chat-search-start">
          <button type="button" disabled={outcome === 'working'} onClick={() => void start()}>
            Start chat with {email}
          </button>
          {outcome && outcome !== 'working' && (
            <p role="status" className="chat-search-result">
              {MESSAGES[outcome]}
            </p>
          )}
        </div>
      )}
    </div>
  )
}

export default NewChatSearch

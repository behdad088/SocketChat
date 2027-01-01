import { callText } from '../call/callText.ts'
import { formatTime } from '../format.ts'
import type { CallInfo, Message } from '../model.ts'

interface CallEntryBubbleProps {
  message: Message
  call: CallInfo
  own: boolean
}

function CallEntryBubble({ message, call, own }: CallEntryBubbleProps) {
  const { text, missed } = callText(call, own)

  return (
    <li data-message-id={message.id} className={`chat-bubble-row${own ? ' chat-bubble-row--own' : ''}`}>
      <div className="chat-bubble-line">
        <div
          className={`chat-bubble chat-call-entry${own ? ' chat-bubble--own' : ''}${missed ? ' chat-call-entry--missed' : ''}`}
        >
          <p className="chat-bubble-text">{text}</p>
          <span className="chat-bubble-meta">
            <time dateTime={message.createdAt}>{formatTime(message.createdAt)}</time>
          </span>
        </div>
      </div>
    </li>
  )
}

export default CallEntryBubble

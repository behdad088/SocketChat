import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { ConnectionState } from '../model.ts'
import type {
  CallAcceptedNotification,
  CallConnectedRequest,
  CallEndedNotification,
  CallRequest,
  CallSignalNotification,
  CallSignalRequest,
  CallUpdatedNotification,
  ChannelUpdatedNotification,
  ChatMessageNotification,
  DeleteMessageRequest,
  EditMessageRequest,
  IncomingCallNotification,
  MessageProcessedNotification,
  PresenceNotification,
  ReadReceiptNotification,
  RemoveReactionRequest,
  SendMessageRequest,
  SendMessageResult,
  SetReactionRequest,
  SettingsNotification,
  StartCallRequest,
  StartCallResult,
  TypingNotification,
  TypingRequest,
} from './types.ts'

export const HUB_PATH = '/hubs/chat'

const RETRY_DELAYS_MS = [0, 2_000, 5_000, 10_000]

const SERVER_CODES = [
  'invalid',
  'not_found',
  'not_allowed',
  'expired',
  'deleted',
  'not_saved_yet',
  'conflict',
  'unavailable',
  'rate_limited',
  'busy',
] as const

export type HubErrorCode = (typeof SERVER_CODES)[number] | 'disconnected' | 'unknown'

// The client sees a HubException as "... HubException: <code>"; the server sends only the stable code.
export function hubErrorCode(error: unknown): HubErrorCode {
  if (!(error instanceof Error)) return 'unknown'
  const code = /HubException: (\w+)\s*$/.exec(error.message)?.[1]
  if (code) return (SERVER_CODES as readonly string[]).includes(code) ? (code as HubErrorCode) : 'unknown'
  if (/connection (being|was) closed|not in the 'Connected' State/i.test(error.message)) return 'disconnected'
  return 'unknown'
}

const ERROR_TEXT: Partial<Record<HubErrorCode, string>> = {
  expired: 'You can only change a message for 15 minutes',
  not_saved_yet: 'This message is still being sent',
  deleted: 'This message was deleted',
  unavailable: 'Chat is unavailable. Try again.',
  disconnected: 'Chat is unavailable. Try again.',
  rate_limited: "You're doing that too fast. Wait a moment.",
}

export function hubErrorText(code: HubErrorCode): string {
  return ERROR_TEXT[code] ?? 'Something went wrong'
}

export interface ChatHubEvents {
  messageReceived(notification: ChatMessageNotification): void
  messageUpdated(notification: ChatMessageNotification): void
  messageProcessed(notification: MessageProcessedNotification): void
  channelUpdated(notification: ChannelUpdatedNotification): void
  presenceChanged(notification: PresenceNotification): void
  readReceipt(notification: ReadReceiptNotification): void
  settingsUpdated(notification: SettingsNotification): void
  typingChanged(notification: TypingNotification): void
  incomingCall(notification: IncomingCallNotification): void
  callAccepted(notification: CallAcceptedNotification): void
  callSignal(notification: CallSignalNotification): void
  callUpdated(notification: CallUpdatedNotification): void
  callEnded(notification: CallEndedNotification): void
  connectionChanged(state: ConnectionState): void
  reconnected(): void
}

export interface ChatHub {
  start(): Promise<void>
  stop(): Promise<void>
  sendMessage(request: SendMessageRequest): Promise<SendMessageResult>
  editMessage(request: EditMessageRequest): Promise<void>
  deleteMessage(request: DeleteMessageRequest): Promise<void>
  setReaction(request: SetReactionRequest): Promise<void>
  removeReaction(request: RemoveReactionRequest): Promise<void>
  typing(request: TypingRequest): Promise<void>
  startCall(request: StartCallRequest): Promise<StartCallResult>
  callRinging(request: CallRequest): Promise<void>
  acceptCall(request: CallRequest): Promise<void>
  declineCall(request: CallRequest): Promise<void>
  endCall(request: CallRequest): Promise<void>
  endCallOnExit(request: CallRequest): Promise<void>
  callSignal(request: CallSignalRequest): Promise<void>
  callConnected(request: CallConnectedRequest): Promise<void>
  rejoinCall(request: CallRequest): Promise<void>
}

export function createChatHub(events: ChatHubEvents, accessToken: () => Promise<string>): ChatHub {
  const connection = new HubConnectionBuilder()
    .withUrl(HUB_PATH, { accessTokenFactory: accessToken })
    // The default policy stops after four attempts; the session restarts it after that too.
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ({ previousRetryCount }) => RETRY_DELAYS_MS[previousRetryCount] ?? 30_000 })
    .configureLogging(LogLevel.Warning)
    .build()

  connection.on('MessageReceived', events.messageReceived)
  connection.on('MessageUpdated', events.messageUpdated)
  connection.on('MessageProcessed', events.messageProcessed)
  connection.on('ChannelUpdated', events.channelUpdated)
  connection.on('PresenceChanged', events.presenceChanged)
  connection.on('ReadReceipt', events.readReceipt)
  connection.on('SettingsUpdated', events.settingsUpdated)
  connection.on('TypingChanged', events.typingChanged)
  connection.on('IncomingCall', events.incomingCall)
  connection.on('CallAccepted', events.callAccepted)
  connection.on('CallSignal', events.callSignal)
  connection.on('CallUpdated', events.callUpdated)
  connection.on('CallEnded', events.callEnded)
  connection.onreconnecting(() => events.connectionChanged('reconnecting'))
  connection.onreconnected(() => {
    events.connectionChanged('connected')
    events.reconnected()
  })
  connection.onclose(() => events.connectionChanged('disconnected'))

  return {
    async start() {
      events.connectionChanged('connecting')
      await connection.start()
      events.connectionChanged('connected')
    },
    stop: () => connection.stop(),
    sendMessage: (request) => connection.invoke<SendMessageResult>('SendMessage', request),
    editMessage: (request) => connection.invoke('EditMessage', request),
    deleteMessage: (request) => connection.invoke('DeleteMessage', request),
    setReaction: (request) => connection.invoke('SetReaction', request),
    removeReaction: (request) => connection.invoke('RemoveReaction', request),
    // send, not invoke: a typing signal is a hint nothing waits on.
    typing: (request) => connection.send('Typing', request),
    startCall: (request) => connection.invoke<StartCallResult>('StartCall', request),
    // An acknowledgement nothing waits on.
    callRinging: (request) => connection.send('CallRinging', request),
    acceptCall: (request) => connection.invoke('AcceptCall', request),
    declineCall: (request) => connection.invoke('DeclineCall', request),
    endCall: (request) => connection.invoke('EndCall', request),
    // send, not invoke: the page is going away and can't wait for an answer.
    endCallOnExit: (request) => connection.send('EndCall', request),
    callSignal: (request) => connection.invoke('CallSignal', request),
    callConnected: (request) => connection.invoke('CallConnected', request),
    rejoinCall: (request) => connection.invoke('RejoinCall', request),
  }
}

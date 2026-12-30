import { create } from 'zustand'
import { emptyChatData, type ChatData, type ConnectionState } from '../model.ts'
import { connectionChanged, openConversationChanged, sessionStarted } from './reducers/session.ts'

export interface ChatActions {
  startSession(me: string): void
  setConnection(state: ConnectionState): void
  setOpenConversation(conversationId: string | null): void
  reset(): void
}

export type ChatStore = ChatData & ChatActions

// Every action is a pure reducer from ./reducers applied to the current data.
export const useChatStore = create<ChatStore>()((set) => {
  const apply = <A extends unknown[]>(reducer: (state: ChatData, ...args: A) => ChatData) =>
    (...args: A) => set((store) => reducer(store, ...args))

  return {
    ...emptyChatData,
    startSession: apply(sessionStarted),
    setConnection: apply(connectionChanged),
    setOpenConversation: apply(openConversationChanged),
    reset: () => set(emptyChatData),
  }
})

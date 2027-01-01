// The receiver owns the expiry: a lost "stopped" signal must never leave "typing…" showing.
export const PEER_TYPING_EXPIRY_MS = 6_000

export interface PeerTyping {
  started(conversationId: string): void
  stopped(conversationId: string): void
  clearAll(): void
  dispose(): void
}

export function createPeerTyping(set: (conversationId: string, typing: boolean) => void): PeerTyping {
  const timers = new Map<string, number>()

  const cancel = (conversationId: string) => {
    window.clearTimeout(timers.get(conversationId))
    timers.delete(conversationId)
  }

  const stopped = (conversationId: string) => {
    cancel(conversationId)
    set(conversationId, false)
  }

  return {
    started(conversationId) {
      cancel(conversationId)
      timers.set(conversationId, window.setTimeout(() => stopped(conversationId), PEER_TYPING_EXPIRY_MS))
      set(conversationId, true)
    },
    stopped,
    clearAll() {
      for (const conversationId of [...timers.keys()]) stopped(conversationId)
    },
    dispose() {
      for (const conversationId of [...timers.keys()]) cancel(conversationId)
    },
  }
}

export const TYPING_REPEAT_MS = 3_000
export const TYPING_IDLE_MS = 5_000

export interface TypingSignal {
  input(text: string): void
  stop(): void
}

// Sends true when typing starts and again at most every TYPING_REPEAT_MS while the text keeps changing, and false
// once it stops. The peer expires a true it hears nothing more about, so a lost false is harmless.
export function createTypingSignal(send: (isTyping: boolean) => void): TypingSignal {
  let typing = false
  let lastSentAt = 0
  let idleTimer: number | undefined

  const stop = () => {
    window.clearTimeout(idleTimer)
    if (!typing) return
    typing = false
    send(false)
  }

  return {
    input(text) {
      if (text.trim().length === 0) {
        stop()
        return
      }
      if (!typing || Date.now() - lastSentAt >= TYPING_REPEAT_MS) {
        typing = true
        lastSentAt = Date.now()
        send(true)
      }
      window.clearTimeout(idleTimer)
      idleTimer = window.setTimeout(stop, TYPING_IDLE_MS)
    },
    stop,
  }
}

import { useEffect, useState } from 'react'
import type { ActiveCall } from '../model.ts'

const TICK_MS = 1_000

// "Now" for the call's status text, ticking every second only while the call is connected.
export function useCallClock(call: ActiveCall | null): number {
  const [now, setNow] = useState(() => Date.now())
  const connected = call?.phase === 'connected'
  useEffect(() => {
    if (!connected) return
    setNow(Date.now())
    const timer = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(timer)
  }, [connected])
  return connected ? now : Date.now()
}

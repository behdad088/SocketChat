import type { ChatApi } from '../api/chatApi.ts'
import { hubErrorCode, type ChatHub } from '../api/hubClient.ts'
import type {
  CallAcceptedNotification,
  CallEndedNotification,
  CallSignalNotification,
  CallSignalType,
  CallUpdatedNotification,
  IceServersDto,
  IncomingCallNotification,
} from '../api/types.ts'
import type { ActiveCall, CallProblem, ChatData } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import {
  callAccepted,
  callAnswering,
  callCleared,
  callEnded,
  callHungUp,
  callMuted,
  callProblem,
  callReconnecting,
  callStartAnswered,
  callStarting,
  callUpdated,
  incomingCall,
  mediaConnected,
} from '../store/reducers/call.ts'
import { createCallEngine, type CallEngine, type CallEngineOptions } from './callEngine.ts'
import type { CallNotifier } from './callNotifications.ts'
import { getMicrophone, MicrophoneError } from './microphone.ts'
import { createTones, type Tones } from './tones.ts'

export const ENDED_SHOWN_MS = 2_000
export const PROBLEM_SHOWN_MS = 8_000
// The server's ring deadline (45 s) and connect deadline (20 s), plus 10 s, in case its CallEnded is lost.
export const CLIENT_RING_TIMEOUT_MS = 55_000
export const CLIENT_CONNECT_TIMEOUT_MS = 30_000

const FORCE_RELAY_KEY = 'socketchat.forceRelay'

export interface CallControllerDeps {
  hub: ChatHub
  api: Pick<ChatApi, 'getIceServers'>
  getMicrophone?: () => Promise<MediaStream>
  createEngine?: (options: CallEngineOptions) => CallEngine
  tones?: Tones
  notifier?: CallNotifier
  now?: () => number
}

export interface CallController {
  startCall(conversationId: string): Promise<void>
  accept(): Promise<void>
  decline(): Promise<void>
  end(): void
  setMuted(muted: boolean): void
  incomingCall(notification: IncomingCallNotification): void
  callAccepted(notification: CallAcceptedNotification): void
  callSignal(notification: CallSignalNotification): void
  callUpdated(notification: CallUpdatedNotification): void
  callEnded(notification: CallEndedNotification): void
  reconnected(): void
  exit(): void
  dispose(): void
}

let current: CallController | null = null

export function setCallController(next: CallController | null): void {
  current = next
}

export function callController(): CallController | null {
  return current
}

function forceRelay(): boolean {
  try {
    return localStorage.getItem(FORCE_RELAY_KEY) === 'true'
  } catch {
    return false
  }
}

function toIceServers(dto: IceServersDto): RTCIceServer[] {
  return dto.ice_servers.map(({ urls, username, credential }) => ({ urls, username, credential }))
}

function acceptProblem(error: unknown): CallProblem {
  const code = hubErrorCode(error)
  return code === 'rate_limited' || code === 'unavailable' ? code : 'failed'
}

function startProblem(error: unknown): CallProblem {
  const code = hubErrorCode(error)
  return code === 'busy' || code === 'rate_limited' ? code : 'failed'
}

function stopTracks(stream: MediaStream): void {
  for (const track of stream.getTracks()) track.stop()
}

export function createCallController(deps: CallControllerDeps): CallController {
  const { hub, api } = deps
  const microphone = deps.getMicrophone ?? getMicrophone
  const createEngine = deps.createEngine ?? createCallEngine
  const tones = deps.tones ?? createTones()
  const now = deps.now ?? Date.now
  const notifier: CallNotifier = deps.notifier ?? { incoming: () => {}, close: () => {} }

  let engine: CallEngine | null = null
  let stream: MediaStream | null = null
  let iceServers: RTCIceServer[] = []
  let pendingSignals: CallSignalNotification[] = []
  // Updates for an outgoing call that came before StartCall answered with its id.
  let early: { callId: string; replay: () => void }[] = []
  let timer: ReturnType<typeof setTimeout> | undefined
  let disposed = false
  // Bumped whenever the current call is replaced or abandoned, so a step still awaiting gives up.
  let attempt = 0

  const held = (): ActiveCall | null => useChatStore.getState().call
  const apply = (reducer: (state: ChatData) => ChatData) => useChatStore.setState((store) => reducer(store))
  const clear = (callId: string) =>
    useChatStore.setState((store) => (store.call?.callId === callId ? { call: null } : {}))

  const setTimer = (ms: number, action: () => void) => {
    clearTimeout(timer)
    timer = setTimeout(action, ms)
  }

  const releaseMedia = () => {
    engine?.close()
    engine = null
    if (stream) stopTracks(stream)
    stream = null
    pendingSignals = []
  }

  const showEnding = () => {
    releaseMedia()
    const call = held()
    const callId = call?.callId ?? null
    setTimer(call?.problem ? PROBLEM_SHOWN_MS : ENDED_SHOWN_MS, () => apply((state) => callCleared(state, callId)))
  }

  const fail = (problem: CallProblem) => {
    apply((state) => callProblem(state, problem))
    showEnding()
  }

  const hangUp = (outcome: string | null) => {
    const call = held()
    if (!call || call.phase === 'ended' || !call.bound) return
    attempt += 1
    if (call.callId) void hub.endCall({ callId: call.callId }).catch(() => {})
    apply((state) => callHungUp(state, outcome))
    showEnding()
  }

  const gone = (callId: string) => {
    if (held()?.callId !== callId) return
    attempt += 1
    apply((state) => callHungUp(state, null))
    showEnding()
  }

  const rejoin = (callId: string) =>
    void hub.rejoinCall({ callId }).catch((error: unknown) => {
      if (hubErrorCode(error) === 'not_found') gone(callId)
    })

  const inPhase = (callId: string, ...phases: ActiveCall['phase'][]) => {
    const call = held()
    return call?.callId === callId && phases.includes(call.phase)
  }

  const connectTimeout = (callId: string) =>
    setTimer(CLIENT_CONNECT_TIMEOUT_MS, () => {
      if (inPhase(callId, 'connecting')) hangUp('failed')
    })

  const startEngine = (role: 'caller' | 'callee', callId: string, media: MediaStream) => {
    engine = createEngine({
      role,
      stream: media,
      iceServers,
      forceRelay: forceRelay(),
      sendSignal: (type: CallSignalType, payload: string) =>
        void hub.callSignal({ callId, type, payload }).catch(() => {}),
      onConnected: (relayed) => {
        apply((state) => mediaConnected(state, now()))
        void hub.callConnected({ callId, relayed }).catch(() => {})
      },
      onReconnecting: (reconnecting) => apply((state) => callReconnecting(state, reconnecting)),
      onGiveUp: () => hangUp(null),
    })
    const started = engine
    for (const signal of pendingSignals.splice(0)) {
      void started.receiveSignal(signal.type, signal.payload).catch(() => {})
    }
    if (role === 'caller') void started.start().catch(() => hangUp(null))
    connectTimeout(callId)
  }

  const updateTones = (call: ActiveCall | null) => {
    if (call?.direction === 'outgoing' && (call.phase === 'calling' || call.phase === 'ringing')) tones.play('ringback')
    else if (call?.direction === 'incoming' && call.phase === 'ringing' && !call.bound) tones.play('ringtone')
    else tones.stop()
  }
  const awaitingId = (callId: string, replay: () => void) => {
    const call = held()
    if (call?.direction !== 'outgoing' || call.callId !== null || call.phase === 'ended') return false
    early.push({ callId, replay })
    return true
  }
  const ringingIn = (call: ActiveCall | null) =>
    call?.direction === 'incoming' && call.phase === 'ringing' && !call.bound ? call : null
  // The call id notified as "Unknown caller", renamed once its chat loads while it still rings in a hidden tab.
  let unnamed: string | null = null
  const renameNotification = (call: ActiveCall | null, channels: ChatData['channels']) => {
    if (!unnamed) return
    const ringing = ringingIn(call)
    if (ringing?.callId !== unnamed) {
      unnamed = null
      return
    }
    const peer = channels[ringing.conversationId]?.peer
    if (!peer || document.visibilityState !== 'hidden') return
    unnamed = null
    notifier.incoming(ringing.conversationId, peer.displayName)
  }
  const unsubscribe = useChatStore.subscribe((store, previous) => {
    if (store.call !== previous.call) {
      updateTones(store.call)
      const stopped = ringingIn(previous.call)
      if (stopped && ringingIn(store.call)?.callId !== stopped.callId) notifier.close(stopped.conversationId)
    }
    renameNotification(store.call, store.channels)
  })

  const controller: CallController = {
    async startCall(conversationId) {
      if (disposed || held()) return
      const channel = useChatStore.getState().channels[conversationId]
      if (!channel) return
      apply((state) => callStarting(state, conversationId, channel.peer.userId))
      early = []
      const mine = ++attempt
      const stale = () => mine !== attempt

      let media: MediaStream
      try {
        media = await microphone()
      } catch (error) {
        if (!stale()) fail(error instanceof MicrophoneError ? error.problem : 'mic_failed')
        return
      }
      if (stale()) return stopTracks(media)
      stream = media

      let servers: IceServersDto | null
      try {
        servers = await api.getIceServers()
      } catch {
        if (!stale()) fail('failed')
        return
      }
      if (stale()) return
      if (!servers) return fail('unavailable')
      iceServers = toIceServers(servers)

      let result
      try {
        result = await hub.startCall({ conversationId })
      } catch (error) {
        if (!stale()) fail(startProblem(error))
        return
      }
      const { callId } = result
      if (stale()) {
        void hub.endCall({ callId }).catch(() => {})
        return
      }
      apply((state) => callStartAnswered(state, result))
      setTimer(CLIENT_RING_TIMEOUT_MS, () => {
        if (inPhase(callId, 'calling', 'ringing')) hangUp('missed')
      })
      const replays = early.filter((update) => update.callId === callId)
      early = []
      for (const update of replays) update.replay()
    },

    async accept() {
      const call = held()
      if (disposed || !call?.callId || call.direction !== 'incoming' || call.phase !== 'ringing' || call.bound) return
      const { callId } = call
      const mine = ++attempt
      const stale = () => mine !== attempt || held()?.callId !== callId

      const [media, servers] = await Promise.allSettled([microphone(), api.getIceServers()])
      const release = () => {
        if (media.status === 'fulfilled') stopTracks(media.value)
      }
      if (stale() || !inPhase(callId, 'ringing')) return release()
      const refuse = (problem: CallProblem) => {
        release()
        void hub.declineCall({ callId }).catch(() => {})
        fail(problem)
      }
      if (media.status === 'rejected') {
        return refuse(media.reason instanceof MicrophoneError ? media.reason.problem : 'mic_failed')
      }
      if (servers.status === 'rejected') return refuse('failed')
      if (!servers.value) return refuse('unavailable')
      iceServers = toIceServers(servers.value)

      // Bound before AcceptCall returns: the server's CallUpdated(connecting) can reach this tab first, and it
      // clears a call that is still unbound.
      stream = media.value
      apply(callAnswering)
      try {
        await hub.acceptCall({ callId })
      } catch (error) {
        if (mine !== attempt) return
        releaseMedia()
        if (hubErrorCode(error) === 'not_found') return clear(callId)
        // The call still rings for the caller, so a decline stops it when the hub can still send.
        void hub.declineCall({ callId }).catch(() => {})
        return fail(acceptProblem(error))
      }
      if (stale()) return
      startEngine('callee', callId, media.value)
    },

    async decline() {
      const call = held()
      if (!call?.callId || call.direction !== 'incoming' || call.phase !== 'ringing' || call.bound) return
      attempt += 1
      const { callId } = call
      clear(callId)
      await hub.declineCall({ callId }).catch(() => {})
    },

    end: () => hangUp(null),

    setMuted(muted) {
      engine?.setMuted(muted)
      apply((state) => callMuted(state, muted))
    },

    incomingCall(notification) {
      const holding = held()
      if (disposed || (holding && (ringingIn(holding) === null || holding.callId === notification.callId))) return
      if (holding) attempt += 1
      apply((state) => incomingCall(state, notification))
      const { callId, conversationId } = notification
      void hub.callRinging({ callId }).catch(() => {})
      if (document.visibilityState === 'hidden') {
        const peer = useChatStore.getState().channels[conversationId]?.peer
        notifier.incoming(conversationId, peer ? peer.displayName : 'Unknown caller')
        if (!peer) unnamed = callId
      }
      setTimer(CLIENT_RING_TIMEOUT_MS, () => {
        const call = held()
        if (call?.callId === callId && !call.bound) clear(callId)
      })
    },

    callAccepted(notification) {
      if (awaitingId(notification.callId, () => controller.callAccepted(notification))) return
      const call = held()
      if (!call || call.callId !== notification.callId || call.direction !== 'outgoing' || !stream || engine) return
      apply((state) => callAccepted(state, notification))
      startEngine('caller', notification.callId, stream)
    },

    callSignal(notification) {
      const call = held()
      if (!call?.bound || call.callId !== notification.callId || call.phase === 'ended') return
      if (engine) void engine.receiveSignal(notification.type, notification.payload).catch(() => {})
      else pendingSignals.push(notification)
    },

    callUpdated(notification) {
      if (awaitingId(notification.callId, () => controller.callUpdated(notification))) return
      const before = held()
      apply((state) => callUpdated(state, notification))
      const after = held()
      if (before && !after) attempt += 1
      if (notification.state === 'connected' && engine?.isTroubled()) {
        apply((state) => callReconnecting(state, true))
      }
      const connected = useChatStore.getState().connection === 'connected'
      if (notification.state === 'reconnecting' && after?.bound && after.callId === notification.callId && connected) {
        rejoin(notification.callId)
      }
    },

    callEnded(notification) {
      if (held()?.callId !== notification.callId) return
      attempt += 1
      apply((state) => callEnded(state, notification))
      if (held()) showEnding()
      else releaseMedia()
    },

    reconnected() {
      const call = held()
      if (call?.bound && call.callId && call.phase !== 'ended') rejoin(call.callId)
    },

    // pagehide also fires on entering the back/forward cache, so the ending must clear for a restored page.
    exit() {
      const call = held()
      if (!call?.bound || call.phase === 'ended') return
      attempt += 1
      if (call.callId) void hub.endCallOnExit({ callId: call.callId }).catch(() => {})
      apply((state) => callHungUp(state, null))
      showEnding()
    },

    dispose() {
      if (disposed) return
      const call = held()
      if (call?.bound && call.callId && call.phase !== 'ended') {
        void hub.endCallOnExit({ callId: call.callId }).catch(() => {})
      }
      disposed = true
      attempt += 1
      early = []
      clearTimeout(timer)
      releaseMedia()
      unsubscribe()
      tones.stop()
      const ringing = ringingIn(held())
      if (ringing) notifier.close(ringing.conversationId)
      useChatStore.setState({ call: null })
    },
  }
  return controller
}

import type { CallSignalType } from '../api/types.ts'

export const RESTART_AFTER_MS = 3_000
export const GIVE_UP_AFTER_MS = 20_000
// A network change usually drops the hub connection too, so a restart offer can be lost on the way.
export const RESTART_REPEAT_MS = 5_000

export interface CallEngineOptions {
  role: 'caller' | 'callee'
  stream: MediaStream
  iceServers: RTCIceServer[]
  forceRelay: boolean
  sendSignal(type: CallSignalType, payload: string): void
  onConnected(relayed: boolean): void
  onReconnecting(reconnecting: boolean): void
  onGiveUp(): void
  createPeerConnection?: (config: RTCConfiguration) => RTCPeerConnection
  playRemote?: (stream: MediaStream) => (() => void) | void
}

export interface CallEngine {
  start(): Promise<void>
  receiveSignal(type: CallSignalType, payload: string): Promise<void>
  setMuted(muted: boolean): void
  isTroubled(): boolean
  close(): void
}

function playThroughAudio(stream: MediaStream): () => void {
  const audio = new Audio()
  audio.autoplay = true
  audio.srcObject = stream
  void audio.play().catch(() => {})
  return () => {
    audio.pause()
    audio.srcObject = null
  }
}

type StatsEntry = Record<string, unknown> & { type?: string }

async function isRelayed(pc: RTCPeerConnection): Promise<boolean> {
  const stats = (await pc.getStats()) as unknown as Map<string, StatsEntry>
  let pair: StatsEntry | undefined
  stats.forEach((entry) => {
    if (entry.type === 'transport' && typeof entry.selectedCandidatePairId === 'string') {
      pair = stats.get(entry.selectedCandidatePairId)
    }
  })
  if (!pair) {
    stats.forEach((entry) => {
      if (!pair && entry.type === 'candidate-pair' && entry.nominated && entry.state === 'succeeded') pair = entry
    })
  }
  const local = typeof pair?.localCandidateId === 'string' ? stats.get(pair.localCandidateId) : undefined
  return local?.candidateType === 'relay'
}

// Roles are fixed: the caller makes every offer, ICE restarts included, and the callee only answers.
export function createCallEngine(options: CallEngineOptions): CallEngine {
  const { role, stream, sendSignal } = options
  const create = options.createPeerConnection ?? ((config: RTCConfiguration) => new RTCPeerConnection(config))
  const pc = create({ iceServers: options.iceServers, iceTransportPolicy: options.forceRelay ? 'relay' : 'all' })

  let closed = false
  let reportedConnected = false
  let troubled = false
  let haveRemote = false
  let restartTimer: ReturnType<typeof setTimeout> | undefined
  let giveUpTimer: ReturnType<typeof setTimeout> | undefined
  let stopRemote: (() => void) | undefined
  const queued: RTCIceCandidateInit[] = []

  for (const track of stream.getTracks()) pc.addTrack(track, stream)

  pc.addEventListener('icecandidate', (event: RTCPeerConnectionIceEvent) => {
    if (!closed && event.candidate) sendSignal('candidate', JSON.stringify(event.candidate.toJSON()))
  })
  pc.addEventListener('track', (event: RTCTrackEvent) => {
    const remote = event.streams[0]
    if (closed || !remote) return
    stopRemote?.()
    stopRemote = (options.playRemote ?? playThroughAudio)(remote) ?? undefined
  })
  pc.addEventListener('connectionstatechange', () => changed(pc.connectionState))

  const offer = async (iceRestart: boolean) => {
    const description = await pc.createOffer(iceRestart ? { iceRestart: true } : undefined)
    if (closed) return
    await pc.setLocalDescription(description)
    if (closed) return
    sendSignal('offer', JSON.stringify({ type: description.type, sdp: description.sdp }))
  }

  const restart = () => {
    clearTimeout(restartTimer)
    restartTimer = undefined
    if (closed) return
    pc.restartIce()
    void offer(true).catch(() => {})
    if (troubled) restartTimer = setTimeout(restart, RESTART_REPEAT_MS)
  }

  const trouble = () => {
    if (troubled) return
    troubled = true
    options.onReconnecting(true)
    giveUpTimer = setTimeout(() => {
      if (!closed) options.onGiveUp()
    }, GIVE_UP_AFTER_MS)
  }

  const recovered = () => {
    clearTimeout(restartTimer)
    clearTimeout(giveUpTimer)
    restartTimer = undefined
    if (troubled) {
      troubled = false
      options.onReconnecting(false)
    }
    if (reportedConnected) return
    reportedConnected = true
    void isRelayed(pc)
      .catch(() => false)
      .then((relayed) => {
        if (!closed) options.onConnected(relayed)
      })
  }

  function changed(state: RTCPeerConnectionState) {
    if (closed) return
    if (state === 'connected') recovered()
    else if (state === 'disconnected') {
      trouble()
      if (role === 'caller' && restartTimer === undefined) restartTimer = setTimeout(restart, RESTART_AFTER_MS)
    } else if (state === 'failed') {
      trouble()
      if (role === 'caller') restart()
    }
  }

  const applyRemote = async (description: RTCSessionDescriptionInit) => {
    await pc.setRemoteDescription(description)
    haveRemote = true
    for (const candidate of queued.splice(0)) await pc.addIceCandidate(candidate).catch(() => {})
  }

  return {
    start: () => offer(false),

    async receiveSignal(type, payload) {
      if (closed) return
      const parsed: unknown = JSON.parse(payload)
      if (type === 'candidate') {
        const candidate = parsed as RTCIceCandidateInit
        if (haveRemote) await pc.addIceCandidate(candidate).catch(() => {})
        else queued.push(candidate)
        return
      }
      if (type === 'offer' && role === 'callee') {
        await applyRemote(parsed as RTCSessionDescriptionInit)
        if (closed) return
        const answer = await pc.createAnswer()
        if (closed) return
        await pc.setLocalDescription(answer)
        if (closed) return
        sendSignal('answer', JSON.stringify({ type: answer.type, sdp: answer.sdp }))
      } else if (type === 'answer' && role === 'caller') {
        await applyRemote(parsed as RTCSessionDescriptionInit)
      }
    },

    setMuted(muted) {
      for (const track of stream.getAudioTracks()) track.enabled = !muted
    },

    isTroubled: () => troubled,

    close() {
      if (closed) return
      closed = true
      clearTimeout(restartTimer)
      clearTimeout(giveUpTimer)
      for (const track of stream.getTracks()) track.stop()
      stopRemote?.()
      pc.close()
    },
  }
}

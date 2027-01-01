import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CallSignalType } from '../api/types.ts'
import {
  createCallEngine,
  GIVE_UP_AFTER_MS,
  RESTART_AFTER_MS,
  RESTART_REPEAT_MS,
  type CallEngineOptions,
} from './callEngine.ts'

class FakePeerConnection extends EventTarget {
  readonly config: RTCConfiguration
  connectionState: RTCPeerConnectionState = 'new'
  readonly calls: string[] = []
  readonly added: RTCIceCandidateInit[] = []
  stats = new Map<string, Record<string, unknown>>()

  constructor(config: RTCConfiguration) {
    super()
    this.config = config
  }

  addTrack() {
    this.calls.push('addTrack')
  }

  async createOffer(options?: RTCOfferOptions) {
    this.calls.push(options?.iceRestart ? 'createOffer(restart)' : 'createOffer')
    return { type: 'offer' as const, sdp: 'offer-sdp' }
  }

  async createAnswer() {
    this.calls.push('createAnswer')
    return { type: 'answer' as const, sdp: 'answer-sdp' }
  }

  async setLocalDescription(description: RTCSessionDescriptionInit) {
    this.calls.push(`setLocalDescription:${description.type}`)
  }

  async setRemoteDescription(description: RTCSessionDescriptionInit) {
    this.calls.push(`setRemoteDescription:${description.type}`)
  }

  async addIceCandidate(candidate: RTCIceCandidateInit) {
    this.calls.push('addIceCandidate')
    this.added.push(candidate)
  }

  restartIce() {
    this.calls.push('restartIce')
  }

  async getStats() {
    return this.stats
  }

  close() {
    this.calls.push('close')
  }

  fire(state: RTCPeerConnectionState) {
    this.connectionState = state
    this.dispatchEvent(new Event('connectionstatechange'))
  }

  emitCandidate(candidate: RTCIceCandidateInit | null) {
    const event = Object.assign(new Event('icecandidate'), {
      candidate: candidate && { toJSON: () => candidate },
    })
    this.dispatchEvent(event)
  }

  emitTrack(stream: MediaStream) {
    this.dispatchEvent(Object.assign(new Event('track'), { streams: [stream] }))
  }
}

interface FakeTrack {
  enabled: boolean
  stopped: boolean
  stop(): void
}

function fakeStream(): { stream: MediaStream; track: FakeTrack } {
  const track: FakeTrack = {
    enabled: true,
    stopped: false,
    stop() {
      this.stopped = true
    },
  }
  const stream = { getTracks: () => [track], getAudioTracks: () => [track] } as unknown as MediaStream
  return { stream, track }
}

function relayStats(candidateType: string) {
  return new Map<string, Record<string, unknown>>([
    ['T', { type: 'transport', selectedCandidatePairId: 'P' }],
    ['P', { type: 'candidate-pair', localCandidateId: 'L' }],
    ['L', { type: 'local-candidate', candidateType }],
  ])
}

function setUp(role: 'caller' | 'callee', overrides: Partial<CallEngineOptions> = {}) {
  let pc: FakePeerConnection | null = null
  const signals: { type: CallSignalType; payload: string }[] = []
  const { stream, track } = fakeStream()
  const options: CallEngineOptions = {
    role,
    stream,
    iceServers: [{ urls: ['turn:test'] }],
    forceRelay: false,
    sendSignal: (type, payload) => signals.push({ type, payload }),
    onConnected: vi.fn(),
    onReconnecting: vi.fn(),
    onGiveUp: vi.fn(),
    createPeerConnection: (config) => {
      pc = new FakePeerConnection(config)
      return pc as unknown as RTCPeerConnection
    },
    playRemote: vi.fn(),
    ...overrides,
  }
  const engine = createCallEngine(options)
  return { engine, options, signals, track, pc: () => pc! }
}

const settle = () => vi.advanceTimersByTimeAsync(0)
const description = (type: 'offer' | 'answer') => JSON.stringify({ type, sdp: `${type}-sdp` })

describe('createCallEngine', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it("the caller's start sends an offer", async () => {
    const { engine, signals, pc } = setUp('caller')

    await engine.start()

    expect(pc().calls).toEqual(['addTrack', 'createOffer', 'setLocalDescription:offer'])
    expect(signals).toHaveLength(1)
    expect(signals[0].type).toBe('offer')
    expect(JSON.parse(signals[0].payload)).toEqual({ type: 'offer', sdp: 'offer-sdp' })
  })

  it('the callee answers an offer', async () => {
    const { engine, signals, pc } = setUp('callee')

    await engine.receiveSignal('offer', description('offer'))

    expect(pc().calls).toEqual(['addTrack', 'setRemoteDescription:offer', 'createAnswer', 'setLocalDescription:answer'])
    expect(signals.map((signal) => signal.type)).toEqual(['answer'])
    expect(JSON.parse(signals[0].payload)).toEqual({ type: 'answer', sdp: 'answer-sdp' })
  })

  it('the caller applies the answer', async () => {
    const { engine, pc } = setUp('caller')
    await engine.start()

    await engine.receiveSignal('answer', description('answer'))

    expect(pc().calls.at(-1)).toBe('setRemoteDescription:answer')
  })

  it('sends each local candidate', () => {
    const { signals, pc } = setUp('caller')
    const candidate = { candidate: 'candidate:1 1 udp 1 10.0.0.1 5000 typ host', sdpMid: '0', sdpMLineIndex: 0 }

    pc().emitCandidate(candidate)
    pc().emitCandidate(null)

    expect(signals).toEqual([{ type: 'candidate', payload: JSON.stringify(candidate) }])
  })

  it('queues candidates that arrive before the remote description', async () => {
    const { engine, pc } = setUp('callee')
    const first = { candidate: 'candidate:1', sdpMid: '0', sdpMLineIndex: 0 }
    const second = { candidate: 'candidate:2', sdpMid: '0', sdpMLineIndex: 0 }

    await engine.receiveSignal('candidate', JSON.stringify(first))
    await engine.receiveSignal('candidate', JSON.stringify(second))
    expect(pc().calls).not.toContain('addIceCandidate')

    await engine.receiveSignal('offer', description('offer'))

    expect(pc().added).toEqual([first, second])
    expect(pc().calls.indexOf('addIceCandidate')).toBeGreaterThan(pc().calls.indexOf('setRemoteDescription:offer'))
  })

  it('reports connected once, relayed through the relay', async () => {
    const { options, pc } = setUp('caller')
    pc().stats = relayStats('relay')

    pc().fire('connected')
    await settle()
    pc().fire('connected')
    await settle()

    expect(options.onConnected).toHaveBeenCalledTimes(1)
    expect(options.onConnected).toHaveBeenCalledWith(true)
  })

  it('reports connected directly for a host candidate', async () => {
    const { options, pc } = setUp('caller')
    pc().stats = relayStats('host')

    pc().fire('connected')
    await settle()

    expect(options.onConnected).toHaveBeenCalledWith(false)
  })

  it('the caller restarts ICE after 3 s disconnected', async () => {
    const { engine, signals, pc } = setUp('caller')
    await engine.start()

    pc().fire('disconnected')
    await vi.advanceTimersByTimeAsync(RESTART_AFTER_MS - 1)
    expect(pc().calls).not.toContain('restartIce')

    await vi.advanceTimersByTimeAsync(1)

    expect(pc().calls).toContain('restartIce')
    expect(pc().calls).toContain('createOffer(restart)')
    expect(signals.filter((signal) => signal.type === 'offer')).toHaveLength(2)
  })

  it('the caller keeps restarting while troubled, because a restart offer can be lost', async () => {
    const { engine, pc } = setUp('caller')
    await engine.start()
    const restarts = () => pc().calls.filter((name) => name === 'restartIce').length

    pc().fire('disconnected')
    await vi.advanceTimersByTimeAsync(RESTART_AFTER_MS)
    expect(restarts()).toBe(1)
    expect(engine.isTroubled()).toBe(true)

    await vi.advanceTimersByTimeAsync(RESTART_REPEAT_MS)
    expect(restarts()).toBe(2)

    pc().fire('connected')
    await vi.advanceTimersByTimeAsync(RESTART_REPEAT_MS * 2)
    expect(restarts()).toBe(2)
    expect(engine.isTroubled()).toBe(false)
  })

  it('a recovery within 3 s does not restart', async () => {
    const { pc } = setUp('caller')

    pc().fire('disconnected')
    await vi.advanceTimersByTimeAsync(RESTART_AFTER_MS - 1)
    pc().fire('connected')
    await vi.advanceTimersByTimeAsync(RESTART_AFTER_MS)

    expect(pc().calls).not.toContain('restartIce')
  })

  it('the caller restarts at once on failed', async () => {
    const { pc } = setUp('caller')

    pc().fire('failed')
    await settle()

    expect(pc().calls).toContain('restartIce')
    expect(pc().calls).toContain('createOffer(restart)')
  })

  it('reports reconnecting on disconnected and recovery on connected', async () => {
    const { options, pc } = setUp('caller')

    pc().fire('disconnected')
    pc().fire('connected')
    await settle()

    expect(vi.mocked(options.onReconnecting).mock.calls).toEqual([[true], [false]])
  })

  it('gives up after 20 s without recovery', async () => {
    const { options, pc } = setUp('caller')

    pc().fire('disconnected')
    await vi.advanceTimersByTimeAsync(GIVE_UP_AFTER_MS - 1)
    pc().fire('failed')
    expect(options.onGiveUp).not.toHaveBeenCalled()

    await vi.advanceTimersByTimeAsync(1)

    expect(options.onGiveUp).toHaveBeenCalledTimes(1)
  })

  it('the callee never offers on failed', async () => {
    const { options, signals, pc } = setUp('callee')

    pc().fire('failed')
    await vi.advanceTimersByTimeAsync(GIVE_UP_AFTER_MS)

    expect(pc().calls).not.toContain('restartIce')
    expect(signals).toEqual([])
    expect(options.onReconnecting).toHaveBeenCalledWith(true)
    expect(options.onGiveUp).toHaveBeenCalledTimes(1)
  })

  it('mute turns the track off', () => {
    const { engine, track } = setUp('caller')

    engine.setMuted(true)
    expect(track.enabled).toBe(false)

    engine.setMuted(false)
    expect(track.enabled).toBe(true)
  })

  it('close stops the tracks and the timers', async () => {
    const { engine, options, track, pc } = setUp('caller')
    pc().fire('disconnected')

    engine.close()
    pc().fire('connected')
    await vi.advanceTimersByTimeAsync(GIVE_UP_AFTER_MS)

    expect(track.stopped).toBe(true)
    expect(pc().calls).toContain('close')
    expect(pc().calls).not.toContain('restartIce')
    expect(options.onGiveUp).not.toHaveBeenCalled()
    expect(options.onConnected).not.toHaveBeenCalled()
  })

  it('forcing the relay sets the transport policy', () => {
    expect(setUp('caller', { forceRelay: true }).pc().config.iceTransportPolicy).toBe('relay')
    expect(setUp('caller').pc().config.iceTransportPolicy).toBe('all')
  })

  it('plays the remote stream', () => {
    const { options, pc } = setUp('callee')
    const remote = fakeStream().stream

    pc().emitTrack(remote)

    expect(options.playRemote).toHaveBeenCalledWith(remote)
  })
})

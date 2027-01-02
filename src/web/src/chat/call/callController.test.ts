import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { ChatHub } from '../api/hubClient.ts'
import type { IceServersDto } from '../api/types.ts'
import { emptyChatData } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import { channelDto } from '../../test/chatFixtures.ts'
import {
  CLIENT_CONNECT_TIMEOUT_MS,
  CLIENT_RING_TIMEOUT_MS,
  createCallController,
  ENDED_SHOWN_MS,
  PROBLEM_SHOWN_MS,
  type CallController,
} from './callController.ts'
import type { CallEngine, CallEngineOptions } from './callEngine.ts'
import { MicrophoneError } from './microphone.ts'

const iceServers: IceServersDto = {
  ice_servers: [{ urls: ['turn:test:3478'], username: 'user', credential: 'secret' }],
  expires_at: '2027-01-02T00:00:00Z',
}

const hubError = (code: string) =>
  new Error(`An unexpected error occurred invoking 'Test' on the server. HubException: ${code}`)

interface FakeEngine extends CallEngine {
  options: CallEngineOptions
}

function setUp() {
  const order: string[] = []
  const track = { enabled: true, stop: vi.fn() }
  const stream = { getTracks: () => [track], getAudioTracks: () => [track] } as unknown as MediaStream
  const hub = {
    startCall: vi.fn(async () => {
      order.push('startCall')
      return { callId: 'CALL1', calleeReachable: true }
    }),
    callRinging: vi.fn().mockResolvedValue(undefined),
    acceptCall: vi.fn(async () => {
      order.push('acceptCall')
    }),
    declineCall: vi.fn().mockResolvedValue(undefined),
    endCall: vi.fn().mockResolvedValue(undefined),
    endCallOnExit: vi.fn().mockResolvedValue(undefined),
    callSignal: vi.fn().mockResolvedValue(undefined),
    callConnected: vi.fn().mockResolvedValue(undefined),
    rejoinCall: vi.fn().mockResolvedValue(undefined),
  }
  const api = {
    getIceServers: vi.fn(async () => {
      order.push('getIceServers')
      return iceServers as IceServersDto | null
    }),
  }
  const getMicrophone = vi.fn(async () => {
    order.push('microphone')
    return stream
  })
  const engines: FakeEngine[] = []
  const createEngine = vi.fn((options: CallEngineOptions) => {
    const engine: FakeEngine = {
      options,
      start: vi.fn().mockResolvedValue(undefined),
      receiveSignal: vi.fn().mockResolvedValue(undefined),
      setMuted: vi.fn(),
      isTroubled: vi.fn().mockReturnValue(false),
      close: vi.fn(),
    }
    engines.push(engine)
    return engine
  })
  const tones = { play: vi.fn(), stop: vi.fn() }
  const notifier = { incoming: vi.fn(), close: vi.fn() }
  const controller = createCallController({
    notifier,
    hub: hub as unknown as ChatHub,
    api,
    getMicrophone,
    createEngine,
    tones,
    now: () => 1000,
  })
  return { controller, hub, api, getMicrophone, createEngine, engines, tones, notifier, track, order }
}

const call = () => useChatStore.getState().call
const settle = () => vi.advanceTimersByTimeAsync(0)

async function started(setup: ReturnType<typeof setUp>) {
  await setup.controller.startCall('C1')
  await settle()
}

async function answered(setup: ReturnType<typeof setUp>) {
  setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })
  await setup.controller.accept()
  await settle()
}

describe('createCallController', () => {
  let controller: CallController | null = null

  beforeEach(() => {
    vi.useFakeTimers()
    const withChannel = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
    useChatStore.setState({ ...withChannel, connection: 'connected' })
  })

  afterEach(() => {
    controller?.dispose()
    controller = null
    useChatStore.getState().reset()
    vi.useRealTimers()
  })

  const make = () => {
    const setup = setUp()
    controller = setup.controller
    return setup
  }

  it('asks for the microphone, then the ICE servers, then starts', async () => {
    const setup = make()

    await started(setup)

    expect(setup.order).toEqual(['microphone', 'getIceServers', 'startCall'])
    expect(setup.hub.startCall).toHaveBeenCalledWith({ conversationId: 'C1' })
    expect(call()).toMatchObject({ callId: 'CALL1', phase: 'calling', peerId: 'peer-C1', calleeReachable: true })
  })

  it('never starts with the microphone refused', async () => {
    const setup = make()
    setup.getMicrophone.mockRejectedValueOnce(new MicrophoneError('mic_denied'))

    await started(setup)

    expect(call()).toMatchObject({ phase: 'ended', problem: 'mic_denied' })
    expect(setup.api.getIceServers).not.toHaveBeenCalled()
    expect(setup.hub.startCall).not.toHaveBeenCalled()
  })

  it('keeps a problem on screen long enough to read', async () => {
    const setup = make()
    setup.getMicrophone.mockRejectedValueOnce(new MicrophoneError('mic_denied'))
    await started(setup)

    await vi.advanceTimersByTimeAsync(ENDED_SHOWN_MS)
    expect(call()).toMatchObject({ phase: 'ended', problem: 'mic_denied' })

    await vi.advanceTimersByTimeAsync(PROBLEM_SHOWN_MS - ENDED_SHOWN_MS)
    expect(call()).toBeNull()
  })

  it('ends unavailable without ICE servers', async () => {
    const setup = make()
    setup.api.getIceServers.mockResolvedValueOnce(null)

    await started(setup)

    expect(call()).toMatchObject({ phase: 'ended', problem: 'unavailable' })
    expect(setup.track.stop).toHaveBeenCalled()
    expect(setup.hub.startCall).not.toHaveBeenCalled()
  })

  it.each([
    ['busy', 'busy'],
    ['rate_limited', 'rate_limited'],
    ['not_found', 'failed'],
  ])('ends %s → %s when StartCall is refused', async (code, problem) => {
    const setup = make()
    setup.hub.startCall.mockRejectedValueOnce(hubError(code))

    await started(setup)

    expect(call()).toMatchObject({ phase: 'ended', problem })
    expect(setup.track.stop).toHaveBeenCalled()
  })

  it('creates the caller engine and offers on CallAccepted', async () => {
    const setup = make()
    await started(setup)

    setup.controller.callAccepted({ callId: 'CALL1' })

    expect(setup.engines).toHaveLength(1)
    expect(setup.engines[0].options).toMatchObject({
      role: 'caller',
      iceServers: [{ urls: ['turn:test:3478'], username: 'user', credential: 'secret' }],
      forceRelay: false,
    })
    expect(setup.engines[0].start).toHaveBeenCalled()
    expect(call()?.phase).toBe('connecting')
  })

  it('rings and acknowledges an incoming call', () => {
    const setup = make()

    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

    expect(call()).toMatchObject({ phase: 'ringing', direction: 'incoming', bound: false })
    expect(setup.hub.callRinging).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.tones.play).toHaveBeenCalledWith('ringtone')
  })

  it('stops ringing without the microphone when answered elsewhere', () => {
    const setup = make()
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

    setup.controller.callUpdated({ callId: 'CALL1', state: 'connecting' })

    expect(call()).toBeNull()
    expect(setup.tones.stop).toHaveBeenCalled()
    expect(setup.getMicrophone).not.toHaveBeenCalled()
  })

  it('binds and creates the callee engine on accept', async () => {
    const setup = make()

    await answered(setup)

    expect(setup.order).toEqual(['microphone', 'getIceServers', 'acceptCall'])
    expect(setup.hub.acceptCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.engines[0].options.role).toBe('callee')
    expect(call()).toMatchObject({ phase: 'connecting', bound: true })
  })

  it('keeps the call when its own CallUpdated(connecting) arrives before the accept returns', async () => {
    const setup = make()
    setup.hub.acceptCall.mockImplementationOnce(async () => {
      setup.controller.callUpdated({ callId: 'CALL1', state: 'connecting' })
    })

    await answered(setup)

    expect(call()).toMatchObject({ callId: 'CALL1', phase: 'connecting', bound: true })
    expect(setup.engines).toHaveLength(1)
    expect(setup.track.stop).not.toHaveBeenCalled()
  })

  it('clears and releases the microphone when accept finds the call gone', async () => {
    const setup = make()
    setup.hub.acceptCall.mockRejectedValueOnce(hubError('not_found'))

    await answered(setup)

    expect(call()).toBeNull()
    expect(setup.track.stop).toHaveBeenCalled()
    expect(setup.engines).toHaveLength(0)
  })

  it.each([
    ['rate_limited', 'rate_limited'],
    ['unavailable', 'unavailable'],
    ['oops', 'failed'],
  ])('ends with a problem when accept fails with %s', async (code, problem) => {
    const setup = make()
    setup.hub.acceptCall.mockRejectedValueOnce(hubError(code))

    await answered(setup)

    expect(call()).toMatchObject({ phase: 'ended', problem })
    expect(setup.hub.declineCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.track.stop).toHaveBeenCalled()
  })

  it("fails visibly even when the decline can't be sent", async () => {
    const setup = make()
    const closed = () => new Error('Invocation canceled due to the underlying connection being closed.')
    setup.hub.acceptCall.mockRejectedValueOnce(closed())
    setup.hub.declineCall.mockRejectedValueOnce(closed())

    await answered(setup)

    expect(call()).toMatchObject({ phase: 'ended', problem: 'failed' })
  })

  it('declines while the microphone prompt is open, and drops the late microphone', async () => {
    const setup = make()
    let grant: (stream: MediaStream) => void = () => {}
    const stream = { getTracks: () => [setup.track], getAudioTracks: () => [setup.track] } as unknown as MediaStream
    setup.getMicrophone.mockImplementationOnce(() => new Promise<MediaStream>((resolve) => (grant = resolve)))
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

    const accepting = setup.controller.accept()
    await setup.controller.decline()
    grant(stream)
    await accepting
    await settle()

    expect(setup.hub.declineCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.hub.acceptCall).not.toHaveBeenCalled()
    expect(setup.track.stop).toHaveBeenCalled()
    expect(call()).toBeNull()
  })

  it('declines when the microphone is refused on accept', async () => {
    const setup = make()
    setup.getMicrophone.mockRejectedValueOnce(new MicrophoneError('mic_denied'))

    await answered(setup)

    expect(setup.hub.declineCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.hub.acceptCall).not.toHaveBeenCalled()
    expect(call()).toMatchObject({ phase: 'ended', problem: 'mic_denied' })
  })

  it("passes signals to this call's engine only", async () => {
    const setup = make()
    await answered(setup)

    setup.controller.callSignal({ callId: 'CALL2', type: 'offer', payload: '{}' })
    setup.controller.callSignal({ callId: 'CALL1', type: 'offer', payload: '{"type":"offer"}' })

    expect(setup.engines[0].receiveSignal).toHaveBeenCalledTimes(1)
    expect(setup.engines[0].receiveSignal).toHaveBeenCalledWith('offer', '{"type":"offer"}')
  })

  it('marks the call connected and tells the server', async () => {
    const setup = make()
    await started(setup)
    setup.controller.callAccepted({ callId: 'CALL1' })

    setup.engines[0].options.onConnected(true)

    expect(call()).toMatchObject({ phase: 'connected', connectedAt: 1000 })
    expect(setup.hub.callConnected).toHaveBeenCalledWith({ callId: 'CALL1', relayed: true })
  })

  it('rejoins from a bound tab on reconnecting', async () => {
    const setup = make()
    await answered(setup)

    setup.controller.callUpdated({ callId: 'CALL1', state: 'reconnecting' })

    expect(setup.hub.rejoinCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(call()?.reconnecting).toBe(true)
  })

  it('hangs up and shows the ending', async () => {
    const setup = make()
    await answered(setup)

    setup.controller.end()

    expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.engines[0].close).toHaveBeenCalled()
    expect(setup.track.stop).toHaveBeenCalled()
    expect(call()?.phase).toBe('ended')

    setup.controller.callEnded({ callId: 'CALL1', outcome: 'completed', durationSeconds: 42 })
    expect(call()).toMatchObject({ outcome: 'completed', durationSeconds: 42 })

    await vi.advanceTimersByTimeAsync(ENDED_SHOWN_MS)
    expect(call()).toBeNull()
  })

  it('ends locally even when EndCall fails', async () => {
    const setup = make()
    await answered(setup)
    setup.hub.endCall.mockRejectedValueOnce(hubError('unavailable'))

    setup.controller.end()
    await settle()

    expect(call()?.phase).toBe('ended')
  })

  it('ends missed when no CallEnded arrives within 55 s', async () => {
    const setup = make()
    await started(setup)

    await vi.advanceTimersByTimeAsync(CLIENT_RING_TIMEOUT_MS - 1)
    expect(setup.hub.endCall).not.toHaveBeenCalled()
    expect(call()?.phase).toBe('calling')

    await vi.advanceTimersByTimeAsync(1)

    expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(call()).toMatchObject({ phase: 'ended', outcome: 'missed' })
  })

  it('ends failed after 30 s connecting', async () => {
    const setup = make()
    await answered(setup)

    await vi.advanceTimersByTimeAsync(CLIENT_CONNECT_TIMEOUT_MS)

    expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(call()).toMatchObject({ phase: 'ended', outcome: 'failed' })
  })

  it('hangs up when the engine gives up', async () => {
    const setup = make()
    await answered(setup)

    setup.engines[0].options.onGiveUp()

    expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(call()?.phase).toBe('ended')
  })

  it('plays the tones that follow the phase', async () => {
    const setup = make()

    await started(setup)
    expect(setup.tones.play).toHaveBeenLastCalledWith('ringback')
    setup.controller.callUpdated({ callId: 'CALL1', state: 'ringing' })
    expect(setup.tones.play).toHaveBeenLastCalledWith('ringback')
    setup.tones.stop.mockClear()

    setup.controller.callAccepted({ callId: 'CALL1' })
    expect(setup.tones.stop).toHaveBeenCalled()

    setup.tones.stop.mockClear()
    setup.controller.end()
    expect(setup.tones.stop).toHaveBeenCalled()
  })

  it('keeps showing reconnecting while the media is still troubled after the server says connected', async () => {
    const setup = make()
    await answered(setup)
    setup.engines[0].options.onConnected(false)
    vi.mocked(setup.engines[0].isTroubled).mockReturnValue(true)
    setup.engines[0].options.onReconnecting(true)

    setup.controller.callUpdated({ callId: 'CALL1', state: 'connected' })

    expect(call()?.reconnecting).toBe(true)
  })

  it('clears the ending after pagehide so the tab can call again', async () => {
    const setup = make()
    await answered(setup)

    setup.controller.exit()
    await vi.advanceTimersByTimeAsync(ENDED_SHOWN_MS)

    expect(setup.hub.endCallOnExit).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(call()).toBeNull()
  })

  it('releases the microphone on pagehide before StartCall answers', async () => {
    const setup = make()
    let answer!: (result: { callId: string; calleeReachable: boolean }) => void
    setup.hub.startCall.mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)))
    void setup.controller.startCall('C1')
    await settle()

    setup.controller.exit()
    answer({ callId: 'CALL1', calleeReachable: true })
    await settle()

    expect(setup.track.stop).toHaveBeenCalled()
    expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    await vi.advanceTimersByTimeAsync(ENDED_SHOWN_MS)
    expect(call()).toBeNull()
  })

  it('notifies an incoming call while the tab is hidden', () => {
    const setup = make()
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })
    expect(setup.notifier.incoming).not.toHaveBeenCalled()
    setup.controller.decline()

    visibility.mockReturnValue('hidden')
    setup.controller.incomingCall({ callId: 'CALL2', conversationId: 'C1', callerId: 'peer-C1' })

    expect(setup.notifier.incoming).toHaveBeenCalledWith('C1', 'Test User')
    visibility.mockRestore()
  })

  it('closes the call notification when the call is answered elsewhere, ends, or clears', async () => {
    const setup = make()
    const ring = (callId: string) =>
      setup.controller.incomingCall({ callId, conversationId: 'C1', callerId: 'peer-C1' })

    ring('CALL1')
    setup.controller.callUpdated({ callId: 'CALL1', state: 'connecting' })
    expect(setup.notifier.close).toHaveBeenCalledTimes(1)

    ring('CALL2')
    setup.controller.callEnded({ callId: 'CALL2', outcome: 'missed', durationSeconds: null })
    expect(setup.notifier.close).toHaveBeenCalledTimes(2)

    ring('CALL3')
    await vi.advanceTimersByTimeAsync(CLIENT_RING_TIMEOUT_MS)
    expect(setup.notifier.close).toHaveBeenCalledTimes(3)
    expect(setup.notifier.close).toHaveBeenLastCalledWith('C1')
  })

  it("closes a ringing call's notification on dispose", () => {
    const setup = make()
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

    setup.controller.dispose()
    controller = null

    expect(setup.notifier.close).toHaveBeenCalledWith('C1')
  })

  it("renames the notification once an unknown caller's chat loads", () => {
    const setup = make()
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C9', callerId: 'peer-C9' })
    expect(setup.notifier.incoming).toHaveBeenCalledWith('C9', 'Unknown caller')

    useChatStore.setState(channelLoaded(useChatStore.getState(), channelDto({ conversation_id: 'C9' })))
    expect(setup.notifier.incoming).toHaveBeenLastCalledWith('C9', 'Test User')

    useChatStore.setState({ connection: 'reconnecting' })
    expect(setup.notifier.incoming).toHaveBeenCalledTimes(2)
    visibility.mockRestore()
  })

  it.each(['answered elsewhere', 'shown'])('does not rename once the call is %s', (change) => {
    const setup = make()
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C9', callerId: 'peer-C9' })

    if (change === 'shown') visibility.mockReturnValue('visible')
    else setup.controller.callUpdated({ callId: 'CALL1', state: 'connecting' })
    useChatStore.setState(channelLoaded(useChatStore.getState(), channelDto({ conversation_id: 'C9' })))

    expect(setup.notifier.incoming).toHaveBeenCalledTimes(1)
    visibility.mockRestore()
  })

  it('releases everything on dispose', async () => {
    const setup = make()
    await answered(setup)

    setup.controller.dispose()
    controller = null
    await vi.advanceTimersByTimeAsync(CLIENT_CONNECT_TIMEOUT_MS)

    expect(setup.engines[0].close).toHaveBeenCalled()
    expect(setup.track.stop).toHaveBeenCalled()
    expect(setup.tones.stop).toHaveBeenCalled()
    expect(setup.hub.endCallOnExit).toHaveBeenCalledWith({ callId: 'CALL1' })
    expect(setup.hub.endCall).not.toHaveBeenCalled()
    expect(call()).toBeNull()
  })
  describe('stale and early call events', () => {
    const second = { callId: 'CALL2', conversationId: 'C2', callerId: 'peer-C2' }

    it('replaces a call that only rings here with a new incoming call', async () => {
      const setup = make()
      setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

      setup.controller.incomingCall(second)
      await settle()

      expect(call()).toMatchObject({ callId: 'CALL2', conversationId: 'C2', phase: 'ringing', bound: false })
      expect(setup.hub.callRinging).toHaveBeenLastCalledWith({ callId: 'CALL2' })
      expect(setup.notifier.close).toHaveBeenCalledWith('C1')
    })

    it('ignores a repeated IncomingCall for the call it holds', async () => {
      const setup = make()
      setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })
      await vi.advanceTimersByTimeAsync(10_000)

      setup.controller.incomingCall({ callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })
      await vi.advanceTimersByTimeAsync(CLIENT_RING_TIMEOUT_MS - 10_000)

      expect(setup.hub.callRinging).toHaveBeenCalledTimes(1)
      expect(call()).toBeNull()
    })

    it('keeps a bound call when another call comes in', async () => {
      const setup = make()
      await answered(setup)
      const before = call()

      setup.controller.incomingCall(second)

      expect(call()).toBe(before)
      expect(setup.hub.callRinging).toHaveBeenCalledTimes(1)
    })

    const startHeld = (setup: ReturnType<typeof setUp>) => {
      let answer: (value: { callId: string; calleeReachable: boolean }) => void = () => {}
      setup.hub.startCall.mockImplementationOnce(
        () => new Promise<{ callId: string; calleeReachable: boolean }>((resolve) => (answer = resolve)),
      )
      const starting = setup.controller.startCall('C1')
      return { starting, answer: (callId: string) => answer({ callId, calleeReachable: true }) }
    }

    it('shows ringing that arrived before StartCall answered', async () => {
      const setup = make()
      const held = startHeld(setup)
      await settle()

      setup.controller.callUpdated({ callId: 'CALL1', state: 'ringing' })
      held.answer('CALL1')
      await held.starting

      expect(call()).toMatchObject({ callId: 'CALL1', phase: 'ringing' })
    })

    it('starts the engine for an accept that arrived before StartCall answered', async () => {
      const setup = make()
      const held = startHeld(setup)
      await settle()

      setup.controller.callAccepted({ callId: 'CALL1' })
      held.answer('CALL1')
      await held.starting

      expect(call()).toMatchObject({ callId: 'CALL1', phase: 'connecting' })
      expect(setup.engines).toHaveLength(1)
      expect(setup.createEngine).toHaveBeenCalledWith(expect.objectContaining({ role: 'caller' }))

      await vi.advanceTimersByTimeAsync(CLIENT_CONNECT_TIMEOUT_MS)
      expect(setup.hub.endCall).toHaveBeenCalledWith({ callId: 'CALL1' })
    })

    it('drops early updates for another call', async () => {
      const setup = make()
      const held = startHeld(setup)
      await settle()

      setup.controller.callUpdated({ callId: 'CALL9', state: 'ringing' })
      held.answer('CALL1')
      await held.starting

      expect(call()).toMatchObject({ callId: 'CALL1', phase: 'calling' })
    })
  })
})

import { describe, expect, it } from 'vitest'
import { emptyChatData, type ChatData } from '../../model.ts'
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
} from './call.ts'

const session: ChatData = { ...emptyChatData, me: 'me' }

const outgoing = (): ChatData =>
  callStartAnswered(callStarting(session, 'C1', 'peer-C1'), { callId: 'CALL1', calleeReachable: true })

const ringing = (): ChatData => incomingCall(session, { callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })

const connected = (): ChatData => mediaConnected(callAccepted(outgoing(), { callId: 'CALL1' }), 1000)

describe('call reducers', () => {
  it('callStarting holds an outgoing bound call and ignores a second start', () => {
    const state = callStarting(session, 'C1', 'peer-C1')

    expect(state.call).toMatchObject({
      callId: null,
      conversationId: 'C1',
      peerId: 'peer-C1',
      direction: 'outgoing',
      phase: 'calling',
      bound: true,
      reconnecting: false,
      muted: false,
      problem: null,
    })
    expect(callStarting(state, 'C2', 'peer-C2')).toBe(state)
  })

  it('callStartAnswered sets the call id and whether the callee is reachable', () => {
    expect(outgoing().call).toMatchObject({ callId: 'CALL1', calleeReachable: true, phase: 'calling' })
  })

  it('incomingCall holds an unbound ringing call and ignores the same call again', () => {
    const state = ringing()

    expect(state.call).toMatchObject({
      callId: 'CALL1',
      peerId: 'peer-C1',
      direction: 'incoming',
      phase: 'ringing',
      bound: false,
    })
    expect(incomingCall(state, { callId: 'CALL1', conversationId: 'C1', callerId: 'peer-C1' })).toBe(state)
  })

  it('incomingCall replaces an unbound ringing call with a new one', () => {
    const state = incomingCall(ringing(), { callId: 'CALL2', conversationId: 'C2', callerId: 'peer-C2' })

    expect(state.call).toMatchObject({ callId: 'CALL2', conversationId: 'C2', phase: 'ringing', bound: false })
  })

  it('incomingCall keeps a bound or outgoing call', () => {
    const next = { callId: 'CALL2', conversationId: 'C2', callerId: 'peer-C2' }
    const answering = callAnswering(ringing())
    const calling = outgoing()

    expect(incomingCall(answering, next)).toBe(answering)
    expect(incomingCall(calling, next)).toBe(calling)
  })

  it('callUpdated(reconnecting) flags only a bound call', () => {
    expect(callUpdated(ringing(), { callId: 'CALL1', state: 'reconnecting' }).call?.reconnecting).toBe(false)
    expect(callUpdated(connected(), { callId: 'CALL1', state: 'reconnecting' }).call?.reconnecting).toBe(true)
  })

  it('callUpdated(ringing) clears reconnecting on a call that already rings', () => {
    const flagged = callReconnecting(callUpdated(outgoing(), { callId: 'CALL1', state: 'ringing' }), true)

    expect(callUpdated(flagged, { callId: 'CALL1', state: 'ringing' }).call).toMatchObject({
      phase: 'ringing',
      reconnecting: false,
    })
  })

  it('callUpdated(ringing) and (connecting) clear reconnecting', () => {
    const flagged = callReconnecting(outgoing(), true)

    expect(callUpdated(flagged, { callId: 'CALL1', state: 'ringing' }).call).toMatchObject({
      phase: 'ringing',
      reconnecting: false,
    })
    expect(callUpdated(flagged, { callId: 'CALL1', state: 'connecting' }).call).toMatchObject({
      phase: 'connecting',
      reconnecting: false,
    })
  })

  it('callUpdated(ringing) moves an outgoing calling call to ringing', () => {
    expect(callUpdated(outgoing(), { callId: 'CALL1', state: 'ringing' }).call?.phase).toBe('ringing')
  })

  it('callUpdated(connecting) clears an unbound incoming call and moves a bound one to connecting', () => {
    expect(callUpdated(ringing(), { callId: 'CALL1', state: 'connecting' }).call).toBeNull()
    expect(callUpdated(callAnswering(ringing()), { callId: 'CALL1', state: 'connecting' }).call?.phase).toBe(
      'connecting',
    )
    expect(callUpdated(outgoing(), { callId: 'CALL1', state: 'connecting' }).call?.phase).toBe('connecting')
  })

  it('callUpdated(connected) keeps an earlier connectedAt and clears reconnecting', () => {
    const reconnecting = callUpdated(connected(), { callId: 'CALL1', state: 'reconnecting' })
    expect(reconnecting.call?.reconnecting).toBe(true)

    const state = callUpdated(reconnecting, { callId: 'CALL1', state: 'connected' })

    expect(state.call).toMatchObject({ phase: 'connected', connectedAt: 1000, reconnecting: false })
  })

  it('callAnswering then callAccepted leave a bound connecting call', () => {
    const answering = callAnswering(ringing())
    expect(answering.call).toMatchObject({ phase: 'connecting', bound: true })

    const caller = callAccepted(outgoing(), { callId: 'CALL1' })
    expect(caller.call).toMatchObject({ phase: 'connecting', bound: true })
  })

  it('mediaConnected sets connected and connectedAt once', () => {
    const state = connected()
    expect(state.call).toMatchObject({ phase: 'connected', connectedAt: 1000 })

    expect(mediaConnected(state, 5000).call?.connectedAt).toBe(1000)
  })

  it('callReconnecting and callMuted set their flags', () => {
    expect(callReconnecting(connected(), true).call?.reconnecting).toBe(true)
    expect(callMuted(connected(), true).call?.muted).toBe(true)
  })

  it('callEnded ends a bound call with its outcome and clears an unbound one', () => {
    const ended = callEnded(connected(), { callId: 'CALL1', outcome: 'completed', durationSeconds: 42 })
    expect(ended.call).toMatchObject({ phase: 'ended', outcome: 'completed', durationSeconds: 42 })

    expect(callEnded(ringing(), { callId: 'CALL1', outcome: 'missed', durationSeconds: null }).call).toBeNull()
  })

  it('callHungUp then callEnded keep the ending and fill in the outcome', () => {
    const hungUp = callHungUp(connected(), null)
    expect(hungUp.call).toMatchObject({ phase: 'ended', outcome: null })

    const state = callEnded(hungUp, { callId: 'CALL1', outcome: 'completed', durationSeconds: 7 })

    expect(state.call).toMatchObject({ phase: 'ended', outcome: 'completed', durationSeconds: 7 })
  })

  it('callProblem ends the call with the problem', () => {
    expect(callProblem(callStarting(session, 'C1', 'peer-C1'), 'busy').call).toMatchObject({
      phase: 'ended',
      problem: 'busy',
    })
  })

  it('callProblem keeps the ending of an incoming call through its CallEnded', () => {
    const refused = callProblem(ringing(), 'mic_denied')

    const state = callEnded(refused, { callId: 'CALL1', outcome: 'declined', durationSeconds: null })

    expect(state.call).toMatchObject({ phase: 'ended', problem: 'mic_denied', bound: true })
  })

  it('ignores every event about another call', () => {
    const state = connected()
    const other = 'CALL2'

    expect(callUpdated(state, { callId: other, state: 'reconnecting' })).toBe(state)
    expect(callAccepted(state, { callId: other })).toBe(state)
    expect(callEnded(state, { callId: other, outcome: 'completed', durationSeconds: 1 })).toBe(state)
    expect(callCleared(state, other)).toBe(state)
  })

  it('callCleared clears the same ended call only', () => {
    const ended = callHungUp(connected(), 'missed')

    expect(callCleared(ended, 'CALL1').call).toBeNull()
    expect(callCleared(ended, 'CALL2')).toBe(ended)
    expect(callCleared(connected(), 'CALL1').call).not.toBeNull()
  })
})

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createTones } from './tones.ts'

class FakeOscillator {
  readonly frequency = { value: 0 }
  started = false
  stopped = false
  connect() {}
  disconnect() {}
  start() {
    this.started = true
  }
  stop() {
    this.stopped = true
  }
}

class FakeContext {
  state: AudioContextState = 'running'
  currentTime = 0
  readonly destination = {}
  readonly oscillators: FakeOscillator[] = []
  closed = false
  resumed = false

  createOscillator() {
    const oscillator = new FakeOscillator()
    this.oscillators.push(oscillator)
    return oscillator
  }

  createGain() {
    return { gain: { value: 0, setValueAtTime: vi.fn() }, connect() {}, disconnect() {} }
  }

  close() {
    this.closed = true
    return Promise.resolve()
  }

  resume() {
    this.resumed = true
    this.state = 'running'
    return Promise.resolve()
  }
}

function setUp(state: AudioContextState = 'running') {
  const contexts: FakeContext[] = []
  const tones = createTones(() => {
    const context = new FakeContext()
    context.state = state
    contexts.push(context)
    return context as unknown as AudioContext
  })
  return { tones, contexts }
}

const frequencies = (context: FakeContext) => context.oscillators.map((oscillator) => oscillator.frequency.value)

describe('createTones', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('the ringback plays 440 and 480 Hz', () => {
    const { tones, contexts } = setUp()

    tones.play('ringback')

    expect(frequencies(contexts[0])).toEqual([440, 480])
    expect(contexts[0].oscillators.every((oscillator) => oscillator.started)).toBe(true)
  })

  it('the ringtone plays 800 Hz', () => {
    const { tones, contexts } = setUp()

    tones.play('ringtone')

    expect(frequencies(contexts[0])).toEqual([800])
  })

  it('playing the same tone again does not restart it', () => {
    const { tones, contexts } = setUp()

    tones.play('ringback')
    tones.play('ringback')

    expect(contexts).toHaveLength(1)
    expect(contexts[0].oscillators).toHaveLength(2)
  })

  it('switching tone stops the first', () => {
    const { tones, contexts } = setUp()

    tones.play('ringback')
    tones.play('ringtone')

    expect(contexts[0].oscillators.every((oscillator) => oscillator.stopped)).toBe(true)
    expect(frequencies(contexts.at(-1)!)).toContain(800)
  })

  it('stop silences every oscillator and closes the context', () => {
    const { tones, contexts } = setUp()
    tones.play('ringtone')

    tones.stop()

    expect(contexts[0].oscillators.every((oscillator) => oscillator.stopped)).toBe(true)
    expect(contexts[0].closed).toBe(true)
  })

  it('plays nothing when Web Audio is unavailable', () => {
    const tones = createTones(() => {
      throw new ReferenceError('AudioContext is not defined')
    })

    expect(() => tones.play('ringtone')).not.toThrow()
    expect(() => tones.stop()).not.toThrow()
  })

  it('a suspended context is resumed', () => {
    const { tones, contexts } = setUp('suspended')

    tones.play('ringtone')

    expect(contexts[0].resumed).toBe(true)
  })
})

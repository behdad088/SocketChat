export type Tone = 'ringback' | 'ringtone'

export interface Tones {
  play(tone: Tone): void
  stop(): void
}

interface Pattern {
  frequencies: number[]
  // Seconds from the start of each cycle during which the tone sounds.
  on: [number, number][]
  periodSeconds: number
}

const PATTERNS: Record<Tone, Pattern> = {
  ringback: { frequencies: [440, 480], on: [[0, 2]], periodSeconds: 6 },
  ringtone: { frequencies: [800], on: [[0, 0.4], [0.6, 1]], periodSeconds: 3 },
}

const VOLUME = 0.15

export function createTones(createContext: () => AudioContext = () => new AudioContext()): Tones {
  let playing: {
    tone: Tone
    context: AudioContext
    oscillators: OscillatorNode[]
    gain: GainNode
    timer: ReturnType<typeof setInterval>
  } | null = null

  const stop = () => {
    if (!playing) return
    const { context, oscillators, gain, timer } = playing
    playing = null
    clearInterval(timer)
    for (const oscillator of oscillators) {
      oscillator.stop()
      oscillator.disconnect()
    }
    gain.disconnect()
    void context.close().catch(() => {})
  }

  return {
    play(tone) {
      if (playing?.tone === tone) return
      stop()
      let context: AudioContext
      try {
        context = createContext()
      } catch {
        return
      }
      if (context.state === 'suspended') void context.resume().catch(() => {})

      const pattern = PATTERNS[tone]
      const gain = context.createGain()
      gain.gain.value = 0
      gain.connect(context.destination)
      const oscillators = pattern.frequencies.map((frequency) => {
        const oscillator = context.createOscillator()
        oscillator.frequency.value = frequency
        oscillator.connect(gain)
        oscillator.start()
        return oscillator
      })

      let next = context.currentTime
      const schedule = () => {
        for (const [from, to] of pattern.on) {
          gain.gain.setValueAtTime(VOLUME, next + from)
          gain.gain.setValueAtTime(0, next + to)
        }
        next += pattern.periodSeconds
      }
      schedule()
      schedule()
      const timer = setInterval(schedule, pattern.periodSeconds * 1000)
      playing = { tone, context, oscillators, gain, timer }
    },
    stop,
  }
}

import { afterEach, describe, expect, it, vi } from 'vitest'
import { getMicrophone, MicrophoneError } from './microphone.ts'

function stubGetUserMedia(getUserMedia: (constraints: MediaStreamConstraints) => Promise<MediaStream>) {
  vi.stubGlobal('navigator', { mediaDevices: { getUserMedia } })
}

async function problemOf(call: Promise<unknown>): Promise<string> {
  try {
    await call
  } catch (error) {
    if (error instanceof MicrophoneError) return error.problem
    throw error
  }
  throw new Error('getMicrophone did not throw')
}

describe('getMicrophone', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it("asks for audio with the spec's processing", async () => {
    const stream = {} as MediaStream
    const getUserMedia = vi.fn().mockResolvedValue(stream)
    stubGetUserMedia(getUserMedia)

    expect(await getMicrophone()).toBe(stream)
    expect(getUserMedia).toHaveBeenCalledWith({
      audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true },
    })
  })

  it.each([
    ['NotAllowedError', 'mic_denied'],
    ['SecurityError', 'mic_denied'],
    ['NotFoundError', 'no_mic'],
    ['NotReadableError', 'mic_failed'],
  ])('%s gives %s', async (name, problem) => {
    stubGetUserMedia(() => Promise.reject(new DOMException('refused', name)))

    expect(await problemOf(getMicrophone())).toBe(problem)
  })

  it('a missing mediaDevices gives insecure_context', async () => {
    vi.stubGlobal('navigator', {})

    expect(await problemOf(getMicrophone())).toBe('insecure_context')
  })
})

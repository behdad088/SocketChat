import type { CallProblem } from '../model.ts'

const CONSTRAINTS: MediaStreamConstraints = {
  audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true },
}

export class MicrophoneError extends Error {
  readonly problem: CallProblem

  constructor(problem: CallProblem) {
    super(`Microphone unavailable: ${problem}`)
    this.name = 'MicrophoneError'
    this.problem = problem
  }
}

function problemOf(error: unknown): CallProblem {
  const name = typeof error === 'object' && error !== null && 'name' in error ? error.name : ''
  if (name === 'NotAllowedError' || name === 'SecurityError') return 'mic_denied'
  if (name === 'NotFoundError') return 'no_mic'
  return 'mic_failed'
}

// Browsers offer no mediaDevices outside a secure context, such as a LAN address served over plain HTTP.
export async function getMicrophone(): Promise<MediaStream> {
  const devices = navigator.mediaDevices as MediaDevices | undefined
  if (!devices?.getUserMedia) throw new MicrophoneError('insecure_context')
  try {
    return await devices.getUserMedia(CONSTRAINTS)
  } catch (error) {
    throw new MicrophoneError(problemOf(error))
  }
}

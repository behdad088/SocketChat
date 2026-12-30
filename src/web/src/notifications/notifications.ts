import { deleteSubscription, getPublicKey, saveSubscription } from './pushApi.ts'

export type EnableResult = 'enabled' | 'denied' | 'unsupported' | 'unavailable'

function isSupported(): boolean {
  return 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window
}

/** The server sends the VAPID public key as base64url; the browser wants its bytes. */
function base64UrlToBytes(value: string): Uint8Array<ArrayBuffer> {
  const base64 = value
    .replace(/-/g, '+')
    .replace(/_/g, '/')
    .padEnd(Math.ceil(value.length / 4) * 4, '=')
  return Uint8Array.from(atob(base64), (char) => char.charCodeAt(0))
}

export async function registerServiceWorker(): Promise<ServiceWorkerRegistration | null> {
  if (!isSupported()) return null
  try {
    return await navigator.serviceWorker.register('/sw.js')
  } catch {
    return null
  }
}

export async function enableNotifications(): Promise<EnableResult> {
  if (!isSupported() || !(await registerServiceWorker())) return 'unsupported'
  if ((await Notification.requestPermission()) !== 'granted') return 'denied'

  const publicKey = await getPublicKey()
  if (!publicKey) return 'unavailable'

  const registration = await navigator.serviceWorker.ready
  const subscription =
    (await registration.pushManager.getSubscription()) ??
    (await registration.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey: base64UrlToBytes(publicKey),
    }))
  await saveSubscription(subscription)
  return 'enabled'
}

/** Never throws, so signing out always completes. */
export async function disableNotifications(): Promise<void> {
  if (!isSupported()) return
  try {
    const registration = await navigator.serviceWorker.getRegistration()
    const subscription = await registration?.pushManager.getSubscription()
    if (!subscription) return
    try {
      await deleteSubscription(subscription.endpoint)
    } finally {
      await subscription.unsubscribe()
    }
  } catch {
    // The server drops a subscription the push service reports gone.
  }
}

/**
 * For an expired session, when the server can no longer be told: the next push to this endpoint gets 410 and the
 * server drops it. Never throws.
 */
export async function unsubscribeLocally(): Promise<void> {
  if (!isSupported()) return
  try {
    const registration = await navigator.serviceWorker.getRegistration()
    await (await registration?.pushManager.getSubscription())?.unsubscribe()
  } catch {
    // Nothing more can be done without the session.
  }
}

export async function isSubscribed(): Promise<boolean> {
  if (!isSupported()) return false
  try {
    const registration = await navigator.serviceWorker.getRegistration()
    return Boolean(await registration?.pushManager.getSubscription())
  } catch {
    return false
  }
}

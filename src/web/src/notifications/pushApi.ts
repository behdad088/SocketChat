import { authFetch } from '../auth/api/authFetch.ts'

const PUSH_PATH = '/v1/chat/push'

/** Returns null when push is not configured on the server. */
export async function getPublicKey(): Promise<string | null> {
  const response = await authFetch(`${PUSH_PATH}/public-key`)
  if (response.status === 404) return null
  if (!response.ok) throw new Error(`Could not load the push key (${response.status}).`)
  const body = (await response.json()) as { public_key: string }
  return body.public_key
}

export async function saveSubscription(subscription: PushSubscription): Promise<void> {
  const { endpoint, keys } = subscription.toJSON()
  const response = await authFetch(`${PUSH_PATH}/subscriptions`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ endpoint, keys: { p256dh: keys?.p256dh, auth: keys?.auth } }),
  })
  if (!response.ok) throw new Error(`Could not save the subscription (${response.status}).`)
}

export async function deleteSubscription(endpoint: string): Promise<void> {
  const response = await authFetch(`${PUSH_PATH}/subscriptions`, {
    method: 'DELETE',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ endpoint }),
  })
  if (!response.ok) throw new Error(`Could not delete the subscription (${response.status}).`)
}

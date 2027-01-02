export interface CallNotifier {
  incoming(conversationId: string, callerName: string): void
  close(conversationId: string): void
}

async function registration(): Promise<ServiceWorkerRegistration | undefined> {
  if (!('serviceWorker' in navigator) || typeof Notification === 'undefined') return undefined
  return navigator.serviceWorker.getRegistration()
}

// Through the service worker: new Notification() throws on Android Chrome, and clicks reach sw.js's handler.
export function createCallNotifier(): CallNotifier {
  // One step at a time, so a close that follows an open sees the notification it opened.
  let queue = Promise.resolve()
  const run = (step: () => Promise<void>) => {
    queue = queue.then(step).catch(() => {})
  }

  return {
    incoming(conversationId, callerName) {
      run(async () => {
        if (typeof Notification === 'undefined' || Notification.permission !== 'granted') return
        await (await registration())?.showNotification(callerName, {
          body: 'Incoming voice call',
          tag: conversationId,
          data: { type: 'call', conversation_id: conversationId },
          requireInteraction: true,
        })
      })
    },

    // Also closes the server's incoming-call push, which shares the tag; a missed-call push is a message and stays.
    close(conversationId) {
      run(async () => {
        const notifications = (await (await registration())?.getNotifications({ tag: conversationId })) ?? []
        for (const notification of notifications) {
          if ((notification.data as { type?: unknown } | null)?.type === 'call') notification.close()
        }
      })
    },
  }
}

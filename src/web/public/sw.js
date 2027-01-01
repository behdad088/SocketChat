// Chat.API only pushes when the recipient has no open connection, so every push is shown. A push that shows
// nothing makes Chrome display its own generic notification instead.
self.addEventListener('push', (event) => {
  let data = {}
  try {
    data = event.data ? event.data.json() : {}
  } catch {
    data = {}
  }

  // An incoming call rings until it is answered or dismissed; a tab closes it when the call is answered or ends.
  const call = data.type === 'call' ? { requireInteraction: true, renotify: true, vibrate: [300, 200, 300] } : {}
  event.waitUntil(
    self.registration.showNotification(data.sender_name ?? 'New message', {
      body: data.preview ?? '',
      tag: data.conversation_id,
      data,
      ...call,
    }),
  )
})

// The tab that registers the worker is otherwise left uncontrolled, and a notification click then opens a second tab.
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()))

self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(
    (async () => {
      const conversationId = event.notification.data?.conversation_id
      const url = conversationId ? `/c/${encodeURIComponent(conversationId)}` : '/'
      // Only windows this worker controls; one it does not, such as a hard-reloaded tab, gets a new tab instead.
      const [open] = await self.clients.matchAll({ type: 'window' })
      if (!open) return self.clients.openWindow(url)
      // The app routes the URL itself, which keeps its state; navigate() would reload the page.
      open.postMessage({ type: 'open-chat', url })
      try {
        await open.focus()
      } catch {
        // The browser can refuse focus; the window has the message either way.
      }
    })(),
  )
})

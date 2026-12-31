// Chat.API only pushes when the recipient has no open connection, so every push is shown. A push that shows
// nothing makes Chrome display its own generic notification instead.
self.addEventListener('push', (event) => {
  let data = {}
  try {
    data = event.data ? event.data.json() : {}
  } catch {
    data = {}
  }

  event.waitUntil(
    self.registration.showNotification(data.sender_name ?? 'New message', {
      body: data.preview ?? '',
      tag: data.conversation_id,
      data,
    }),
  )
})

self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(
    (async () => {
      const conversationId = event.notification.data?.conversation_id
      const url = conversationId ? `/c/${encodeURIComponent(conversationId)}` : '/'
      const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
      const open = windows.find((client) => new URL(client.url).origin === self.location.origin)
      if (!open) return self.clients.openWindow(url)
      // The app routes the URL itself, which keeps its state; navigate() would reload the page.
      await open.focus()
      open.postMessage({ type: 'open-chat', url })
    })(),
  )
})

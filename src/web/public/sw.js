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
      const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
      const open = windows.find((client) => new URL(client.url).origin === self.location.origin)
      if (open) return open.focus()
      return self.clients.openWindow('/')
    })(),
  )
})

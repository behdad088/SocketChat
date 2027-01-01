# Use Web Push for Browser Notifications

**Status:** Accepted
**Date:** 2026-12-30

## Context

A user whose browser tab is closed still needs to hear about a new message. SignalR only reaches open tabs. The web
app is a plain React app served by nginx, with no native shell. Browsers deliver background notifications through the
Push API: a service worker receives a push from the browser vendor's push service and shows a notification.

## Decision

Chat.API sends Web Push messages itself, signed with a VAPID key pair (RFC 8292), through
`Lib.Net.Http.WebPush`.

- **No third-party notification service.** VAPID needs only a key pair in configuration. Every major browser's push
  service accepts it, so there is no vendor account, SDK or extra cost. Without `WebPush:PublicKey`, `PrivateKey` and
  `Subject`, push is off: the public-key endpoint answers 404 and nothing is sent.
- **Send on `persisted`, from its own queue.** `MessagePushConsumer` reads `chat.api.message.processed.push`, bound to
  the same `chat.message.processed` exchange as the queue that drives the SignalR `MessageProcessed`, so the message is
  already in the database and a slow push service never delays the ticks. The notification never shows a message that
  was later rejected or failed.
- **Skip muted chats and online recipients.** A chat the recipient muted sends nothing. A recipient with a live
  connection (see presence in Redis) already sees the message in the open tab. If presence can't be read, the push is
  sent anyway: a duplicate is better than a missed notification.
- **Payload.** `{ "type": "message", "conversation_id", "message_id", "sender_id", "sender_name", "preview" }`. The
  preview is the first 100 characters. Push services see only the encrypted payload.
- **Headers.** `TTL` is one day. `Urgency` is `high`. `Topic` is the conversation id, so an undelivered older
  notification for the same chat is replaced.
- **Best effort.** A `404` or `410` from the push service deletes that subscription. Other failures are logged.
  Push never fails or retries the consumer. A redelivered event may notify twice; the service worker's notification
  `tag` (the conversation id) collapses them.
- **Bounded sends.** Sends run inside the consumer, so each request gives up after 10 seconds and a `429` is not
  retried. A subscription is saved only for an `https` endpoint on port 443 under a browser push service host
  (`fcm.googleapis.com`, `push.services.mozilla.com`, `notify.windows.com`, `push.apple.com`, or one listed in
  `WebPush:AdditionalEndpointHosts`), so the server never posts to a host a user picked.

Subscriptions are stored in `mt_doc_pushsubscriptiondocument`, one per push endpoint. When a browser signs into another
account, its endpoint moves to that account.

## Consequences

- The payload is decrypted on the device, but it leaves the server for the browser vendor's push service. The preview
  is therefore limited to the first 100 characters.
- Notifications reach only browsers whose user turned them on in the app; iOS Safari needs the app installed to the
  home screen.
- The dev VAPID pair in `docker-compose.override.yml` is for local use only. Production keys come from configuration
  and are never committed.
- Rolling back to a build without the push consumer leaves `chat.api.message.processed.push` bound with nothing
  reading it, so it fills up. Delete the queue by hand after such a rollback.

# SocketChat Web

The SocketChat web frontend: a React 19 + TypeScript + Vite SPA. Currently
ships the auth UI shell — `/login`, `/register`, `/forgot-password` (public)
and `/` (protected, placeholder home page) — routed with `react-router-dom`.
Forms are UI-only for now: submitting does nothing, and there's no real
authentication yet.

To view the protected `/` page without a backend, set a fake token in the
browser devtools console:

```js
localStorage.setItem('access_token', 'fake')
```

Any truthy value in `access_token` satisfies the route guard; removing it
(or clearing localStorage) bounces you back to `/login`.

## Commands

- `npm run dev` — start the Vite dev server with HMR.
- `npm run lint` — run Oxlint.
- `npm run build` — type-check (`tsc -b`) and build for production into `dist/`.

## Trying browser notifications

Chat.API sends a Web Push notification for a new message when the recipient has no open tab. Service workers only
run on HTTPS or `localhost`, so use `http://localhost:3000` (nginx) or the Vite dev server, not a LAN address.
`docker-compose.override.yml` has a local-only VAPID key pair (`WebPush__PublicKey`, `WebPush__PrivateKey`,
`WebPush__Subject`). Without those settings the server turns push off and the button says so.

1. `docker compose up` from `src/`.
2. Sign in at `http://localhost:3000` as two users in two browsers (or a normal and a private window).
3. In the first browser, click **Enable notifications** and allow them, then close that tab.
4. There is no chat screen yet, so send the message from the second browser's devtools console. Open
   `https://localhost:7064/hc` once in that browser to accept the dev certificate, then run this on
   `http://localhost:3000` with the first user's id (in the first browser's console:
   `JSON.parse(atob(localStorage.getItem('access_token').split('.')[1])).sub`):

   ```js
   const token = localStorage.getItem('access_token')
   const { id } = await (await fetch('/v1/chat/conversations', {
     method: 'POST',
     headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
     body: JSON.stringify({ recipient_id: '<first user id>' }),
   })).json()
   const socket = new WebSocket(`wss://localhost:7064/hubs/chat?access_token=${token}`)
   socket.onopen = () => {
     socket.send(JSON.stringify({ protocol: 'json', version: 1 }) + '\x1e')
     socket.send(JSON.stringify({ type: 1, target: 'SendMessage', arguments: [
       { conversationId: id, content: 'test', repliedTo: null, correlationId: crypto.randomUUID() },
     ] }) + '\x1e')
   }
   ```

   A system notification shows the sender's name and the first 100 characters.
5. Mute the chat for the first user (`PATCH /v1/chat/channels/<second user id>` with `{ "state": "muted" }`) and send
   again: no notification. Keep the first user's tab open: no notification either.

Signing out deletes the browser's subscription on the server and unsubscribes it.

With `npm run dev`, `/v1/chat` is proxied to `VITE_CHAT_PROXY_TARGET` (default `https://localhost:7064`, Chat.API
in docker compose).

## Vite template notes

This project started from the standard Vite React + TypeScript template. If
you need type-aware lint rules, see the
[Oxlint rules documentation](https://oxc.rs/docs/guide/usage/linter/rules)
and edit `.oxlintrc.json`.

# SocketChat Web

The SocketChat web frontend: a React 19 + TypeScript + Vite SPA. After sign-in it shows a two-pane chat: the chat
list on the left, the open conversation on the right (one pane at a time below 720 px). It talks to Chat.API over
REST (`/v1/chat`) and SignalR (`/hubs/chat`).

- `src/auth` — sign-in, registration, tokens and cross-tab sign-out.
- `src/chat/api` — the typed REST client and the hub client.
- `src/chat/store` — one Zustand store; every rule is a pure reducer in `store/reducers`, unit tested.
- `src/chat/session` — starts the hub for the signed-in user and catches up after a reconnect.
- `src/chat/components` — the screens; they read selectors and call store actions.

## Commands

- `npm run dev` — start the Vite dev server with HMR.
- `npm test` — run the Vitest suite.
- `npm run lint` — run Oxlint.
- `npm run build` — type-check (`tsc -b`) and build for production into `dist/`.

With `npm run dev`, `/v1/chat` and `/hubs/chat` are proxied to `VITE_CHAT_PROXY_TARGET` (default
`https://localhost:7064`, Chat.API in docker compose).

## End-to-end tests

`e2e/` holds Playwright tests that place real voice calls between the two seeded users, in Chromium with a fake
microphone. They run against the Docker stack, not in CI.

1. `docker compose up` from `src/`. The tests sign in as `AliceSmith@email.com` and `BobSmith@email.com` (password
   `Pass123$`), which Identity.API seeds.
2. `npx playwright install chromium`, once.
3. `npm run e2e`. Set `E2E_BASE_URL` to test another address (default `http://localhost:3000`).

Each user may start 5 calls a minute, refilling 1 a minute, and a run places 3 per user. Wait about three minutes
between full runs, or a call ends with "Too many calls. Wait a moment." A run also looks each user up by email once,
from a budget of 50 lookups a day. A run signs each user in once, in a global setup, and keeps the sign-ins in
`e2e/.auth/` (git-ignored). A failed test keeps its trace in `test-results/` (`npx playwright show-trace <file>`).

## Manual check

Service workers only run on HTTPS or `localhost`, so use `http://localhost:3000` (nginx) or the Vite dev server, not
a LAN address. `docker-compose.override.yml` has a local-only VAPID key pair; without it the server turns push off
and the notifications switch says so.

1. `docker compose up` from `src/`. Register two users and verify both emails (only verified emails can be found).
2. Sign in as each user in a different browser (or a normal and a private window).
3. **Start a chat:** in the first browser, type the second user's exact email in the search box and pick
   "Start chat with …". The chat opens; it joins the list with its first message.
4. **Send:** a message shows 🕓, then ✓ once saved, then ✓✓ when the other user reads it.
5. **Edit, delete, react:** from the ⌄ menu on a message (long-press on a phone). Edit and delete work on your own
   messages for 15 minutes. Reactions show under the bubble on both sides; + opens every emoji.
6. **Emoji:** 😊 beside the message box opens the emoji picker; a picked emoji goes in at the cursor.
7. **Read receipts:** turn them off in ⋮ on either side; ✓✓ no longer shows for either user. Turn them back on.
8. **Mute and archive** from the ⌄ menu on a list row. A muted chat shows 🔕 and sends no notification. An archived
   chat moves to the Archived folder, and a new message brings it back to the list.
9. **Notifications:** turn them on in ⋮ and allow them, then close every tab of the app for that user and keep the
   browser running. A message from the other user shows a notification; clicking it opens that chat.
10. **Reconnect:** turn the network off (devtools → Network → Offline). The banner shows "Reconnecting…". Send a
   message, then turn the network back on: nothing is lost or shown twice, and messages sent meanwhile appear.
11. **Sign out in one tab:** with the app open in two tabs of the same browser, signing out in one sends the other to
    sign-in.
12. **Voice call:** press 📞 in a chat header. The other user's browser rings and shows the incoming call. Accept;
    both sides see the timer and hear each other. Mute stops your audio; End finishes the call, and both timelines
    show `📞 Voice call · m:ss`.
13. **Move during a call:** open another chat. The call panel stays on top, and its name goes back to the call's chat.
14. **Decline:** the caller sees "Call declined", the callee's timeline shows "Declined voice call".
15. **Missed call:** don't answer. After about 45 s the caller sees "No answer", and the callee's timeline shows a
    red "Missed voice call".
16. **Hidden tab:** with notifications allowed, put the callee's tab in the background and call. A notification
    shows, and it goes away when the call is answered or ends.
17. **Blocked microphone:** block the microphone for the site and call. The panel explains how to allow it.
18. **Phone on the LAN:** a call from `http://<LAN address>:3000` ends with "Calls need a secure (https) connection."
    Calls need HTTPS anywhere but `localhost`.

Signing out deletes the browser's push subscription on the server and unsubscribes it.

## Vite template notes

This project started from the standard Vite React + TypeScript template. If
you need type-aware lint rules, see the
[Oxlint rules documentation](https://oxc.rs/docs/guide/usage/linter/rules)
and edit `.oxlintrc.json`.

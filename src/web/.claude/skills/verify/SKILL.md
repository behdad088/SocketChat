---
name: verify
description: Build, launch, and drive the SocketChat web app (src/web) to verify changes end-to-end in a real browser.
---

# Verifying src/web changes

## Launch

```bash
cd src/web
npm install        # if node_modules missing
npm run dev        # serves http://localhost:5173 (run in background)
```

`npm run lint` (oxlint) and `npm run build` (tsc + vite) are the static gates; they are not verification.

## Drive (headless browser)

The app is a client-side SPA — curl only proves the HTML shell serves; routing, redirects, and rendering need a real browser. Recipe that works on this machine:

1. In a scratch dir: `npm i --cache ./npm-cache puppeteer-core` (the `--cache` flag matters — the sandbox blocks `~/.npm`; puppeteer-core drives installed Chrome, no browser download).
2. Launch with `executablePath: '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'`, `headless: true`.
3. SPA navigations are client-side: after `goto`/`click`, wait ~400ms before asserting `location.pathname`.

## Backend for login flows

Login is wired to Identity.API (ROPC via `/connect/token`, client `web-client`), reached through the vite proxy (`/connect`, `/api` → `VITE_IDENTITY_PROXY_TARGET`, default `https://localhost:7063`). To drive real sign-in:

```bash
cd src && docker compose up -d identityDb rabbitmq
cd Services/Identity/Identity.API && dotnet run --no-launch-profile --urls "https://localhost:5007"   # background
cd src/web && VITE_IDENTITY_PROXY_TARGET=https://localhost:5007 npm run dev                           # background
```

Seeded user: `AliceSmith@email.com` / `Pass123$`.

## Flows worth driving

- Auth guard: `localStorage.clear()` → `/` and unknown URLs must land on `/login`. Authenticated state needs all three keys — `access_token`, `refresh_token`, and a future `expires_at` (epoch ms) — a lone fake `access_token` no longer passes the guard.
- Login: submit wrong password → `.auth-error` shows "Invalid email or password." and stays on `/login`; correct credentials → redirect to `/`, tokens + `auth_email` stored, home shows the email and a Sign out button.
- Refresh mechanism: set `expires_at` to the past, then `const m = await import('/src/auth/authFetch.ts'); await m.getValidAccessToken()` in the page — expiry must move to the future and `refresh_token` must rotate (one-time-use). `m.authFetch('/connect/userinfo')` must return 200. A bogus refresh token must throw and clear all tokens.
- Logout: click Sign out → tokens cleared, guard bounces to `/login`.
- Register (needs `mailpit` container up — emails go SMTP :1025, inspect via `http://localhost:8025/api/v1/messages`): fresh email → "Check your inbox" state + resend button (each send bumps mailpit's total); duplicate email → "An account with this email already exists."; weak password → server's identity-policy message; mismatched confirm → client-side error. New accounts can sign in immediately (no `RequireConfirmedEmail`).
- Forgot password: known and unknown emails both show the generic "reset link has been sent" state (known email actually lands in mailpit).
- Email links land on the SPA (identity `web_url` config): pull the message text from `http://localhost:8025/api/v1/message/{id}` and extract the first URL. Verification links open `/email-verification?code=…` (auto-verifies, success state; re-use shows "already activated"). Reset links open `/reset-password?code=…&returnUrl=…` (validates code → new-password form → success; then old password must fail login and the new one must succeed; re-used links show the invalid state). Codes are one-time-use, so each run needs a freshly registered account.
- Dark/light: headless Chrome inherits the OS scheme (dark on this machine) — capture both explicitly via `page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light'|'dark' }])`.
- Collect `page.on('console')` errors throughout; expect none (401/400 fetch noise from deliberate bad-credential checks is expected).

## Gotchas

- Vite may pick a different port if 5173 is busy — read the dev-server output.
- Puppeteer's mouse click (`page.click('button::-p-text(...)')`) can silently miss buttons in headless; dispatch a DOM click instead: `page.$eval('button', b => b.click())`.

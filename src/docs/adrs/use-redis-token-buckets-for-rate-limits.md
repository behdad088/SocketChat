# Use Redis Token Buckets for Chat Rate Limits

**Status:** Accepted
**Date:** 2026-12-31

## Context

Any verified user can look another user up by exact email and message them. Nothing limited how fast that could
happen, so one account or a script could walk a list of addresses through `GET /v1/chat/users` to learn who has an
account, start chats with many strangers, or flood one person with messages, edits and reactions. A person chatting
normally must never notice a limit. Chat.API runs as several instances behind the Redis backplane, and is redeployed
often.

## Decision

Each user has a token bucket, a "jar", per limit, kept in Redis as a hash `chat:ratelimit:{<userId>}:<jar>`. A jar
holds up to its capacity and gets one token back at a fixed interval; an action takes one token from each of its jars.

| Jar | Capacity | One token back every | Taken by |
|---|---|---|---|
| `send-burst` | 10 | 1 s | a send with a new correlation id |
| `send-hourly` | 200 | 18 s | the same send |
| `edit` | 30 | 2 s | edits, deletes and reactions |
| `typing` | 10 | 2 s | a typing signal, started or stopped; a refused one is dropped |
| `lookup-minute` | 10 | 6 s | an email lookup, found or not |
| `lookup-daily` | 50 | 28.8 min | the same lookup |
| `new-chat` | 20 | 72 min | starting a conversation that doesn't exist yet |
| `requests` | 300 | 200 ms | every `/v1/chat` REST request |

- **One Lua script.** It refills every jar for the time elapsed, takes from all of them or from none, and returns how
  long to wait. It reads the time from Redis `TIME`, so instances with skewed clocks agree, and expires a key once
  its jar would be full again. Redis runs one script at a time, so two instances can't both take the last token.
- **Charging rules.** A resend of a correlation id already reserved is free, so a reconnect never trips the limit;
  reopening an existing chat is free.
- **Fail open.** When Redis is unreachable every action is allowed and a warning is logged.
- **Limits are configuration** (`RateLimits:<Jar>:Capacity`, `RateLimits:<Jar>:RefillEvery`), validated at start-up.

### Alternatives considered

- **Fixed-window counters in Redis** (`INCR` with an expiry). Less code and the same protection against spam, but a
  caller can spend a full window at the end of one and again at the start of the next, waits after a burst run to
  the end of the window, and a daily cap resets all at once at midnight. The jar has none of those edges.
- **ASP.NET Core's in-memory rate limiter.** Each instance would count on its own, so N instances allow N times the
  limit, and a deploy would reset the daily caps. Identity keeps it: it runs as one instance and has no Redis.
- **nginx `limit_req`.** It only sees client addresses, and nothing inside the WebSocket that carries the hub.

## Consequences

- Every limited request costs one Redis round trip.
- The daily caps are a rolling day: someone who used all 20 new chats gets one back about every 72 minutes, not all
  at midnight.
- A Redis outage turns the limits off rather than turning chat off.
- The hub answers a refusal with `rate_limited`, except for typing signals, which it drops; REST answers `429` with
  `Retry-After`.

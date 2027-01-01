# Typing Indicators Are Ephemeral

**Status:** Accepted
**Date:** 2027-01-01

## Context

In a one-to-one chat the other person should see "typing…" while someone writes, as in WhatsApp. A typing signal is
worth something for a few seconds and nothing after that. It has to reach the peer on whichever Chat.API instance
holds their connection, it must never be left showing after the writer stopped or vanished, and it must not cost a
database write per keystroke. Tabs close, networks drop and connections end without warning, so a "stopped typing"
signal can always be lost.

## Decision

Typing is a hint relayed through the hub and never stored.

- **Hub.** `Typing({ conversationId, isTyping })` checks the caller is a participant, using the Redis membership cache
  so it also works while Postgres is down, and sends `TypingChanged({ conversationId, userId, isTyping })` to the
  other participant only. The Redis backplane carries it to their instance.
- **Sender.** The browser sends `true` when the text becomes non-empty, and again at most every 3 s while the text
  keeps changing. It sends `false` after 5 s without a keystroke, when the text is cleared or sent, and when the chat
  is closed. It uses SignalR `send`, which doesn't wait for a reply.
- **Receiver.** The browser shows "typing…" until a `false` arrives, the peer's message arrives, the peer goes
  offline, the connection drops, or 8 s pass without another `true`. The expiry is what guarantees a lost
  "stopped" can't leave the indicator stuck. It is 8 s because repeats ride on keystrokes: someone still typing can
  go 3 s without a repeat and then pause for up to 5 s before the next keystroke sends one.
- **Failures are dropped.** A malformed request fails as `invalid`. Past that, an unknown conversation, a caller who
  isn't a participant, an empty `typing` jar or unreadable membership all end the call silently. The client isn't
  waiting for an answer and the user has nothing to do about it.
- **Always shown.** Typing isn't tied to the read-receipts setting.

### Alternatives considered

- **Typing state in Redis with a TTL.** A key per typist, plus a sweep that announces "stopped" when it expires, gives
  the server one view of who is typing. It adds keys, a sweeper and expiry handling for state that lives for
  seconds, and the receiver still needs its own expiry when an announcement is lost.
- **A SignalR group per conversation.** Broadcasting to a group skips the membership lookup, but every connection
  must rejoin its groups after each reconnect, and everything else in Chat.API addresses users, not groups.

## Consequences

- Every typing signal costs three Redis round trips on the server: the rate-limit jar, the membership lookup and the
  backplane publish.
- Typing from two devices at once shows as one typist. A stop from one device can hide the indicator for up to 3 s
  until the other device repeats.
- Nothing about typing survives a reconnect or a restart, and nothing needs to.

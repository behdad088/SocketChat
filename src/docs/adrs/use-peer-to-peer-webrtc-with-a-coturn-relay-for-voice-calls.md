# Use Peer-to-Peer WebRTC With a coturn Relay for Voice Calls

**Status:** Accepted
**Date:** 2027-01-01

## Context

Two people who already have a one-to-one chat should be able to call each other, as in WhatsApp. SocketChat may run
on a home server for a family, and calls have to connect wherever the family is:
- on the same Wi-Fi;
- on mobile data, where carriers often put many phones behind one shared address;
- on office networks that block unknown traffic.

The audio must not go through a third party. The web client is also where WebRTC gets learned, so the call code should
show how WebRTC works rather than hide it.

A browser-to-browser call needs three things:
1. **Signalling.** A way to swap offers, answers and ICE candidates before any audio flows.
2. **Address discovery (STUN).** Each browser learns its public address.
3. **A relay (TURN).** A server both browsers can reach, for when no direct path exists.

WebRTC encrypts media end to end (DTLS-SRTP), so a relay forwards packets it cannot read.

## Decision

Calls are peer-to-peer WebRTC. The signalling goes over ChatHub. A self-hosted coturn server provides STUN and TURN.

- **Media:** browser to browser when ICE finds a direct path, and through coturn when it doesn't. The web client uses
  `RTCPeerConnection` directly, with no wrapper library.
- **Signalling:** ChatHub relays offers, answers and candidates between the two connections bound to the call. It
  already reaches users on any Chat.API instance through the Redis backplane.
- **Referee:** Chat.API keeps each call's state in Redis: ringing, connecting, connected, a busy lock per user, and
  deadlines. It decides how a call ends when a tab vanishes or a deadline passes. Browsers report what they see; they
  don't decide the outcome.
- **Fixed roles:** the caller always makes the offers, including ICE restarts, and the callee always answers.
  - Offers can't collide, so the "perfect negotiation" pattern isn't needed.
  - The cost: a callee whose network changes waits for the caller's restart, which starts after 3 s of
    `disconnected`.
- **Relay credentials:** `GET /v1/chat/calls/ice-servers` issues TURN REST credentials:
  - username `<unix expiry seconds>:<user id>`;
  - password base64(HMAC-SHA1(secret, username)).

  coturn checks them with `use-auth-secret` and a shared `static-auth-secret`, so no user database is shared.
  coturn checks the expiry when an allocation is created, so credentials last 12 h: longer than any call, including
  the new allocations an ICE restart makes.
  Strangers can't use the relay without credentials from an authenticated user.
- **Relay limits:**
  - coturn refuses to relay to private, loopback and link-local addresses, so a relay user can't reach devices on the
    server's network. It also refuses the special-purpose, documentation and reserved ranges, and the IPv6 forms that
    carry an IPv4 address (`::ffff:0:0/96`, NAT64's `64:ff9b::/96` and the local-use NAT64 `64:ff9b:1::/48`), which
    could otherwise reach a private IPv4 address.
    A bare `denied-peer-ip=::` must not be added: coturn 4.7.0 matches every IPv4 peer against it;
  - it relays UDP only (`no-tcp-relay`); otherwise anyone holding a credential could open TCP connections from the
    server to any host;
  - the relay ports are 49160–49260 UDP, one per allocation;
  - a browser allocates once per TURN URL per network interface on every ICE attempt, and Chrome keeps the earlier
    attempts' allocations until the call ends. Measured in a forced-relay call with four ICE restarts: 5 allocations per
    side per attempt on a laptop with extra network adapters, so the fourth restart needed 25. A phone on one network makes 2, one per TURN URL;
  - each user may hold 30 allocations at once (`user-quota`, one troubled call with its four restarts and some room),
    all users together 100 (`total-quota`, matching the port range), and each session moves at most 64000 bytes/s
    (`max-bps`, about 8× Opus voice). These also bound allocations chained through coturn's own address, which stays
    allowed as a peer.
- **Coturn's own address.** coturn rewrites any peer address on its `external-ip`, on any port, to its own relay
  address before it applies the peer rules.
  - When both sides relay through it, each peer is the other's relay address, so it comes out as coturn's container
    address.
  - coturn therefore has a fixed address on the `backend` network (172.28.0.11), and `turnserver.conf` allows that
    one address as a peer, in every environment.
- **Local development:** coturn advertises `127.0.0.1` as its external address, and Docker publishes the ports. A
  relay-only call between two tabs on one laptop then connects.

### Call state in Redis

| Key | Type | Holds |
| --- | --- | --- |
| `chat:call:{<callId>}` | hash | conversation, caller, callee, state, both bound connections, times, and, once ended, the outcome, duration and entry message id, and `unannounced` until `CallEnded` is sent |
| `chat:call:user:{<userId>}` | string | the user's active call id: the busy lock, free once that call is gone or ended |
| `chat:call:deadlines` | sorted set | `<kind>:<callId>` members, scored by when they are due |

Every key expires after 6 h at the latest, so a bug can never leave a user busy for ever.

- **The hash is the truth. The deadline set only wakes the sweeper.** The sweeper claims a due member by moving its
  score forward by a lease (10 s). It then reads the hash and acts only if the call still matches: a ring deadline
  ends a call that is still ringing, and does nothing to one that was accepted. A claimed member that isn't
  cancelled comes due again after the lease. The sweeper releases a handled member only while it still carries its
  claim score, so a deadline rescheduled meanwhile survives. For the entry deadline, that lease is the retry interval.
  The sweeper starts each claimed deadline without waiting for the others, so an entry publish stalled by a slow
  broker doesn't hold back other calls. An instance runs one handler per deadline at a time, and claims no more while
  100 are in flight.
- **No script spans two hash slots,** so the store works on Redis Cluster, as the rest of Chat.API's Redis code does.
  The atomic part of each change is a script on the call's hash. Steps that touch other keys are ordered so that
  repeating them is safe.
- **Taking a busy lock checks its holder in a separate step.** When the lock is taken, the store reads the holder
  call's `state`; if the call is gone or ended, a one-key script swaps the lock only if it still names that holder. A
  call id is never reused, so a dead holder stays dead between the read and the swap. A release that failed, or a crash
  between ending a call and releasing its users, therefore never leaves anyone busy until the 6 h expiry.
- **Ending a call:**

  | Step | A crash after it leaves |
  | --- | --- |
  | 1. Schedule the entry deadline (5 s). | A wake-up for a call that hasn't ended. The sweeper releases it. |
  | 2. Set the hash to `ended` with the outcome, the duration, a new entry message id and, for an announced ending, `unannounced`, if the state allows it. This is the single place that decides the one ending. | An ended call whose users are still locked. The entry deadline releases them and publishes the entry. |
  | 3. Release both busy locks, each only while it still holds this call. | The same: the entry deadline publishes. |
  | 4. Send `CallEnded` to every tab of both users and clear `unannounced`. If the send fails, stop here. | The entry deadline resends `CallEnded` while `unannounced` is set, then publishes. |
  | 5. Publish the entry (the pending cache, then `MessageCreated`). | A published entry whose hash remains. The retry publishes it again with the same message id, and the EventProcessor saves it once. |
  | 6. Delete the hash and the entry deadline. | Nothing. |

- **Accepting a call and losing a bound connection** schedule their deadline before they change the hash. A deadline
  left by a change that then failed finds the hash unchanged and is released.
- **Rejoining.** A bound tab sends `RejoinCall` whenever it hears `reconnecting`. A rejoin that rebinds the side
  announces `reconnecting` while the other side is still lost, and the stored state otherwise. A rejoin from the
  connection already bound, with nothing lost on its side, announces nothing, so the two can't loop.
- **Starting a call** creates the hash as `starting`, schedules the ring deadline, then takes the caller's and the
  callee's busy locks, and only then sets `ringing` and rings the callee. A crash or a Redis error before `ringing`
  leaves a `starting` call. Its ring deadline releases whatever was locked and deletes it, without an entry or
  `CallEnded`, because nobody heard it ring. `starting` is never sent to clients.

### Alternatives considered

- **A self-hosted SFU (LiveKit) and its SDK.** All audio goes through the server, and the SDK handles connecting,
  reconnecting and devices. Group calls would come almost free. But:
  - the SDK hides the WebRTC this project wants to show;
  - it adds a second system that decides who is in a call, beside ChatHub;
  - every call uses the home server's bandwidth.

  This is the upgrade path if group calls are ever wanted.
- **A managed service (Twilio, Daily).** No media servers to run, but it costs money, hides WebRTC, and sends the
  family's audio through a third party.
- **STUN only, no relay.** Simpler to run, but calls fail whenever neither side can reach the other directly, which is
  common on mobile data.
- **Perfect negotiation.** Either side could renegotiate. That is needed when both sides add media on their own, but
  an audio-only call with fixed roles never collides.

## Consequences

- A direct call reveals each side's IP address to the other. That is acceptable between people who already chat;
  there is no "relay every call" setting.
- Chat.API owns call state in Redis. It needs deadlines and a sweeper, so a vanished tab can never leave a call
  ringing or a user busy.
- coturn is one more service to run and keep patched. It needs UDP ports, which Docker publishes slowly for large
  ranges, hence the small range.
- Chat.API and coturn must share the same secret. A mismatch makes every relayed call fail, while direct calls keep
  working.

### Deploying on a home server

- Start the stack with `docker compose -f docker-compose.yml -f <your override>`. A plain `docker compose up` also
  loads `docker-compose.override.yml`, the dev override, with its public secret `socketchat-dev-turn-secret` and
  `external-ip=127.0.0.1`. Your override sets coturn's `--static-auth-secret` and `--external-ip`, and Chat.API's
  `Turn__Secret`, `Turn__StunUrls` and `Turn__TurnUrls`, with the same secret on both sides and the public host name in
  the URLs. It also carries everything else the dev override sets for the .NET services (connection strings,
  certificates, ports), so copying the dev override and changing these values is the easy start.
- coturn's mount of `coturn/turnserver.conf` and its ports are in `docker-compose.yml`, and coturn reads that file
  without `-c`, so an override's `command` keeps the deny list, quotas and `no-tcp-relay`. An override that replaces
  coturn's `volumes` must keep that mount.
- Chat.API warns at startup when it still has the dev secret: always outside Development, and in Development as soon
  as a TURN URL names a host other than `localhost`, `127.0.0.1` or `[::1]`. It refuses to start on a TURN URL without
  `turn:` or `turns:`, a STUN URL without `stun:` or `stuns:`, or a `Turn__CredentialTtl` outside 1 hour to 7 days.
- Running the services in Production (`ASPNETCORE_ENVIRONMENT=Production`) needs Identity's certificate to be trusted
  by Chat.API, or `Authentication__MetadataAddress` pointed at Identity's public HTTPS host: only Development accepts
  the self-signed certificate.
- Forward 3478 UDP and TCP, and 49160–49260 UDP, from the router to the server. If you widen the port range, raise
  `total-quota` with it.
- Set coturn's `external-ip` to the public IP, or to `<public IP>/172.28.0.11`. With Docker's bridge network, the
  private half is the address coturn relays on, not the server's LAN address. Keep `allowed-peer-ip=172.28.0.11` in
  `turnserver.conf`: without it, calls where both sides relay fail.
- **Home Wi-Fi to mobile data.**
  - The Wi-Fi device's public address is also the server's public IP, so coturn rewrites it to its own address and
    never reaches the device through the router.
  - What matters is that the Wi-Fi device can reach coturn at the public host name. Then it relays too, and the call
    connects relay to relay. That needs hairpin NAT on the router, or local DNS that points the host name at the
    server.
  - The other way is `allowed-peer-ip` for the home subnet only, which lets coturn reach the devices' own addresses.
    That lets any authenticated relay user reach that subnet.
- **TURN over TLS on 443** (`turns:`) is a follow-up, for networks that allow nothing but HTTPS.
- Browsers allow the microphone only on HTTPS pages (or `localhost`).

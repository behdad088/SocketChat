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
  Credentials last 12 h, longer than any call, because coturn also checks the expiry when an allocation is refreshed.
  Strangers can't use the relay without credentials from an authenticated user.
- **Relay limits:**
  - coturn refuses to relay to private, loopback and link-local addresses, so a relay user can't reach devices on the
    server's network;
  - it relays UDP only (`no-tcp-relay`); otherwise anyone holding a credential could open TCP connections from the
    server to any host;
  - the relay ports are 49160–49200 UDP, enough for about 20 simultaneous relayed calls.
- **Coturn's own address.** coturn rewrites any peer address on its `external-ip`, on any port, to its own relay
  address before it applies the peer rules.
  - When both sides relay through it, each peer is the other's relay address, so it comes out as coturn's container
    address.
  - coturn therefore has a fixed address on the `backend` network (172.28.0.11), and `turnserver.conf` allows that
    one address as a peer, in every environment.
- **Local development:** coturn advertises `127.0.0.1` as its external address, and Docker publishes the ports. A
  relay-only call between two tabs on one laptop then connects.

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

- Forward 3478 UDP and TCP, and 49160–49200 UDP, from the router to the server.
- Set coturn's `external-ip` to the public IP, or to `<public IP>/172.28.0.11`. With Docker's bridge network, the
  private half is the address coturn relays on, not the server's LAN address. Keep `allowed-peer-ip=172.28.0.11` in
  `turnserver.conf`: without it, calls where both sides relay fail.
- Replace `socketchat-dev-turn-secret` in both coturn and Chat.API (`Turn__Secret`), and set `Turn__StunUrls` and
  `Turn__TurnUrls` to the public host name.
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

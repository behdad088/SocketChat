# Reconcile Chat Profiles Against Identity

**Status:** Accepted
**Date:** 2026-12-31

## Context

Chat keeps its own copy of every user's profile so it never calls Identity on a request path. The copy is filled only
by Identity's `UserCreated`, `UserUpdated` and `UserDeleted` events. An event that never arrives, or that ends in an
`_error` queue after its retries, leaves Chat out of step for good: a user who can't be found or messaged, an old
name or email, or the personal data of someone who deleted their account. Identity hard-deletes a user row, so after
a deletion nothing in Identity remembers the user. The requirement is that Chat catches up within a few minutes,
deletes included.

## Decision

Chat.EventProcessor runs a sync round 30 s after start and then every 5 minutes. A round:

1. Reads every Chat profile's id, version and tombstone flag.
2. Reads every Identity user's id and version, page by page, from `GET /api/internal/users`. Any failure ends the
   round before it writes anything.
3. Fetches the full records of users Chat is missing or holds at a lower version from
   `POST /api/internal/users/query`, 100 at a time, and saves each with the same version-guarded upsert the event
   consumers use.
4. Erases each live Chat profile whose id Identity no longer lists, with the same tombstone `UserDeleted` writes.

Identity serves the two endpoints only to the `chat-profile-sync` client, through a client-credentials token for its
own scope `identity.users.read`. User tokens are refused.

- **Snapshot first.** Chat is read before Identity, so a profile written by an event while a round runs is never
  mistaken for a deleted user.
- **Tombstones at `int.MaxValue`.** A sync erase is final (Identity never reuses an id), so the tombstone takes a
  version no late `UserCreated` or `UserUpdated` can beat. A real `UserDeleted` arriving later is ignored.
- **Erase guard.** A round that would erase more than 10% of live profiles and more than 10 of them erases none and
  logs an error. A wiped or misconfigured Identity then can't empty Chat. Both numbers are configuration.
- **One user per write.** Each user is saved in its own session; a conflict with a concurrent event fails that user
  only, and the next round retries it.
- **No lock.** Every write is version-guarded, so two event processors running rounds at once only repeat work.

Events stay the fast path. The seeder and external sign-ins publish `UserCreated` too, so the sync is a safety net.

## Consequences

- Drift is repaired within one interval, about 5 minutes, without replaying `_error` queues.
- A round with no drift reads two lists and writes nothing.
- Chat holds every id in memory during a round, about 100 bytes a user. That is fine into the hundreds of thousands;
  past that, the compare would go range by range.
- Chat.EventProcessor now depends on Identity being reachable, but only for the sync. A failed round logs a warning
  and the next one runs on schedule. A token Identity rejects, for example after its signing key changed, is dropped
  and requested again once.
- Identity's seeder reuses alice's and bob's ids. Deleting one of them, or wiping Identity's database alone, leaves
  Chat with a tombstone or a newer version for an id Identity lists again. Versions can't say which side is right, so
  the round leaves those users alone and logs a warning naming them; locally, `docker compose down -v` starts clean.

## Alternatives considered

- **Identity re-sends every user through its outbox.** No new endpoint, but every user is published every round even
  when nothing drifted, deletes can't be expressed without Identity keeping deleted ids, and when Chat's consumer is
  the cause of the drift the re-sent events fail the same way.
- **Chat reads Identity's database.** The least code, but it ties Chat to Identity's tables, which the services'
  separation rules out.
- **Look a user up in Identity when a search misses.** Fixes missing users only, never stale or deleted ones.

# Profile Document
Identity service stores user information in a PostgreSQL database. The schema is designed to support efficient retrieval and management of user data, including authentication and authorization details.
The Chat Service will have its own Profile document table to avoid cross-service dependencies, guarantee fast queries, and ensure that user data is available even if the Identity service is down. The Profile document will contain essential user information, such as user ID, username, and email.

Any changes to the user data in the Identity service will be published to the Chat Service via an event bus, ensuring that the Profile document remains up-to-date. The Chat Service will subscribe to these events and update its Profile document accordingly.

NOTE: Event handling is idempotent and order-tolerant: an incoming event whose `Version` is less than or equal to the stored document's `Version` is ignored. This protects against duplicate and out-of-order delivery from the event bus.

## Tables

| Table                              | data             | Description |
|------------------------------------|------------------|-------------|
| `mt_doc_profiledocument`           | `Profile`        | Stores essential user information for the Chat Service, including user ID, username, and email. This table is updated via events from the Identity service to ensure data consistency and availability. |
| `mt_doc_userchanneldocument`       | `UserChannel`    | One row per user per conversation. Holds the per-user view of a conversation (state, pin, read position). |
| `mt_doc_conversationdocument`      | `Conversation`   | Stores conversation-level information shared by all participants. |
| `mt_doc_messagedocument`           | `Message`        | Stores the messages sent in a conversation. |
| `mt_doc_messageversiondocument`    | `MessageVersion` | Stores a snapshot of the message document for every content edit. |
| `mt_doc_usersettingsdocument`      | `UserSettings`   | Per-user Chat settings. A user without a row has the defaults. |
| `mt_doc_pushsubscriptiondocument`  | `PushSubscription` | One browser push subscription (Web Push endpoint and keys) per row. |

## schema
`mt_doc_profiledocument`

| Properties     | Type     | IsNullable | description                                                                            |
|----------------|----------|------------|----------------------------------------------------------------------------------------|
| Id             | string   | no         | string in guid format                                                                  |
| Username       | string   | no         | username of the user                                                                   |
| Firstname      | string   | yes        | user firstname                                                                         |
| Lastname       | string   | yes        | user lastname                                                                          |
| DisplayName    | string   | yes        | If the display name is null, the app can pick firstname and lastname as display name   |
| Email          | string   | no         | user email address                                                                     |
| EmailConfirmed | boolean  | yes        | whether Identity has verified the email; null for profiles saved before it was tracked |
| PhoneNumber    | string   | yes        | user phone number                                                                      |
| ProfilePicture | string   | yes        | user profile picture                                                                   |
| IsActive       | boolean  | yes        | whether the user account is active                                                     |
| LastOnline     | datetime | yes        | UTC timestamp                                                                          |
| Quote          | string   | yes        | user general message in the profile                                                    |
| IsDeleted      | boolean  | no         | true once the user has been deleted in the Identity service (see Data Deletion)        |
| DeletedAt      | datetime | yes        | UTC timestamp of the deletion. Null if not deleted                                     |
| Version        | int      | no         | version number, incremented on every change                                            |

NOTE: The `Version` field mirrors the version number from the Identity service events. It is used for event idempotency (see the note above); no change history is kept for profiles in the Chat Service. The Identity service owns the user data and its audit trail.

NOTE: `Firstname`, `Lastname` and `PhoneNumber` are nullable because they mirror what the Identity service's user events carry: a nullable name and last name, and no phone number yet. Blank strings from Identity are stored as null.

NOTE: Online status lives in Redis, not in this document. Chat.API keeps each hub connection in `chat:presence:{<userId>}` and `chat:presence:connections` (sorted sets scored by expiry, pushed forward by a heartbeat), and a user whose last connection closes or expires goes into `chat:presence:offline-due`, with the time of that disconnect in `chat:presence:{<userId>}:last-online`. A removed connection is marked in `chat:presence:{<userId>}:removed:<connectionId>` for twice the connection TTL, so the expiry sweep repeating a disconnect changes nothing; connecting again clears the mark. After a short grace with no new connection, `LastOnline` is set to that time, and conversation peers are told the user is offline. A sweep claims each check for a lease, and a check whose announcement fails comes due again when the lease ends. A reconnect that cancels a claimed check is announced online, since peers may already have heard "offline". `LastOnline` is the only profile field the Chat Service writes itself: the upsert from Identity events keeps it, writing it doesn't change `Version`, and a `LastOnline` older than the stored one is ignored.

**Access patterns**
*  **Id**: Retrieve the profile document by user ID.
*  **Ids**: Retrieve several profiles at once, for example to render the chat list.
*  **Email**: Find a user by exact email, case-insensitive, to start a chat (`GET /v1/chat/users?email=`). Only profiles
   that are not deleted and whose `EmailConfirmed` is not false are found; a null `EmailConfirmed` counts as verified.
   Index `mt_doc_profiledocument_idx_email` on `lower(Email)`.

# User Channel Document
This table marks the channel between two users; it will be used to retrieve the conversation between two users. The table will be updated when a new conversation is created between two users.

When a user starts a new conversation with another user, we first check for an existing conversation. If there is none, **two** entries are created in this table — one per participant — sharing a single unique conversation ID. Both rows must be created in the same transaction as the Conversation document.

Because the Id `{user_id}:{peer_user_id}` is deterministic, concurrent creation (both users initiating a conversation at the same time) is handled by inserting on the Id: the transaction that commits second fails on the existing rows and rolls back, including its own Conversation document, and its retry finds the existing row and reuses its ConversationId instead of creating a duplicate.

Each user owns their own row, so per-user preferences (state, pin, read position) apply only to that user and never leak to the other participant.

`State` and `IsPinned` are only ever changed by the row's owner, so they are written with a patch and no version check: the last write wins, and a message persisted at the same moment (which bumps `Version`) does not make the change fail.

A new message moves an archived channel back to `Active` for both participants, so it is never hidden in the archive; a muted channel stays muted.

## schema
`mt_doc_userchanneldocument`

| Field               | Type     | IsNullable | description                                                                                                              |
|---------------------|----------|------------|--------------------------------------------------------------------------------------------------------------------------|
| Id                  | string   | no         | {user_id}:{peer_user_id}, example:  `d9360022-d706-4670-bf05-6c7e0a043732:3d7babc6-b1ed-485c-b598-82d607ee7b4d`          |
| ConversationId      | string   | no         | conversation id, example:  `01KX6WMD905AN68KKFWQVDNCHZ`                                                                  |
| UserId              | string   | no         | id of the user who owns this row, example:  `d9360022-d706-4670-bf05-6c7e0a043732`                                       |
| PeerUserId          | string   | no         | id of the other participant, example:  `3d7babc6-b1ed-485c-b598-82d607ee7b4d`                                            |
| State               | string   | yes        | active, muted or archived                                                                                                |
| IsPinned            | boolean  | no         | true if the conversation is pinned                                                                                       |
| IsPrivate           | boolean  | no         | true if this user has made the conversation private (see NOTE below)                                                    |
| LastReadMessageId   | string   | yes        | ULID of the last message this user has read. Unread messages are those with Id > LastReadMessageId. Null = nothing read. |
| LastMessageId       | string   | yes        | ULID of the newest message reflected in LastMessageAt and LatestMessageBody (see NOTE below).                            |
| LastMessageAt       | datetime | yes        | UTC timestamp of the latest message in the conversation, denormalized here for display in the chat list.                 |
| LatestMessageBody   | string   | yes        | Preview of the latest message: its first 200 characters, never splitting an emoji. Empty when that message is deleted.   |
| LatestCall          | object   | yes        | `{ CallerId, Outcome, DurationSeconds }` when the latest message is a call entry; null otherwise. The client renders it. |
| TotalUnreadMessages | int      | no         | The total unread messages since the last read (LastReadMessageId). default is set to 0                                   |
| Version             | int      | no         | version number, used for optimistic concurrency; no change history is kept for channel documents                         |

NOTE: Read state is tracked with `LastReadMessageId` rather than a per-message status. Marking a conversation as read is a single write to this row, and because message IDs are ULIDs (lexicographically sortable by time), the unread count is simply the number of messages with `Id > LastReadMessageId` sent by the other participant. Deleted messages are not counted, and call entries count only when their outcome is `missed` or `busy`. `LastReadMessageId` only moves forward, and it may be the id of a message that is still pending (delivered but not persisted yet); persisting that message later must not count it as unread. The write is checked against `Version`, so a message persisted while the count is being taken makes the write fail, and the caller retries with a fresh count.

NOTE: `LastMessageId` is the write high-water mark for the denormalized latest-message fields (`LastMessageAt`, `LatestMessageBody`) and is separate from `LastReadMessageId`, which tracks read state. Competing consumers can persist messages out of order, so a writer only overwrites those fields when its message's ULID is greater than the stored `LastMessageId`. A ULID comparison is exact; comparing `LastMessageAt` timestamps is not, because of clock skew and same-millisecond messages.

NOTE: `LastMessageId`, `LastMessageAt` and `LatestMessageBody` are duplicated onto both participants' channel rows whenever a message is sent, so that "list my conversations, newest first" is a single indexed query on this table without joining to `mt_doc_conversationdocument`. The list is ordered by `LastMessageId`, not `LastMessageAt`: a ULID is unique and time-ordered, so the paging cursor never ties, while two conversations can share a timestamp.

NOTE: Setting `IsPrivate` to true retroactively soft-deletes (`IsDeleted`/`DeletedAt`, same mechanism as an individual message delete) every message previously sent by that user in the conversation; the other participant is left seeing only their own messages. This is one-way; turning `IsPrivate` back off does not restore the deleted messages. `LastMessageAt`, `LatestMessageBody`, and `TotalUnreadMessages` on both participants' channel rows are recomputed afterward to reflect the surviving messages.

**Access patterns**
*  **Id**: {user_id}:{peer_user_id}. to get the conversation between two users.
*  **UserId**: the chat list. A user's channels that have at least one message, pinned channels first, then by `LastMessageId` descending, paged with a `(IsPinned, LastMessageId)` cursor. Archived channels are left out, and listed on their own when asked for.

**indexes**
*  **Id**: primary key
*  **(UserId, IsPinned, LastMessageId)**: composite secondary index for the chat list (`mt_doc_userchanneldocument_idx_chat_list`).

# Conversation Document
This table stores the conversation channel information shared by all participants, like the participant list. The table will be updated when a new message is sent in the conversation.

## schema
`mt_doc_conversationdocument`

| Field         | Type     | IsNullable | description                                              |
|---------------|----------|------------|----------------------------------------------------------|
| Id            | string   | no         | conversation id, example:  `01KX6WMD905AN68KKFWQVDNCHZ`  |
| Participants  | array    | no         | Array of user ids in the conversation                    |
| CreatedAt     | datetime | no         | UTC timestamp of when the conversation was created       |
| LastMessageId | string   | yes        | ULID of the newest message reflected in LastMessageAt    |
| LastMessageAt | datetime | yes        | UTC timestamp of the latest message in the conversation  |

NOTE: The chat-list query reads last-activity time from the user channel documents, not from here; this copy is the conversation-level source of truth, kept for future-proofing (e.g. group conversations, where updating one conversation document beats fanning out to N channel rows per message). It also allows the denormalized `LastMessageAt` on channel rows to be repaired/backfilled if they drift.

NOTE: Chat.API keeps a copy of `Participants` in Redis at `chat:conversation:{<conversationId>}` (a JSON array, 30-day TTL refreshed on each read), written when the conversation starts and whenever a send finds it missing. Participants never change, so the copy is never invalidated. The hub reads it first, so sends to a conversation it holds keep working while Postgres is down; a deleted recipient is then refused when the message is saved instead of when it is sent.

NOTE: `LastMessageAt` is written on every message send, which makes this document a write hot spot for busy conversations. Like on the user channel document, it is only overwritten by a message whose ULID is greater than the stored `LastMessageId`. We use a patch/partial update (not full-document optimistic concurrency) for this field, or be prepared to retry on version conflicts.

**Access patterns**
*  **Id**: {conversation id}. to get the conversation between two users.

# Message Document
This table stores the messages sent in a conversation. The table will be updated when a new message is sent in the conversation. The message id will be a ULID and will be unique across all conversations. The message id will be used to retrieve the message, and the ULID ordering will be used to sort the messages in the conversation. The message id will be generated by the chat service.

## schema
`mt_doc_messagedocument`

| Field          | Type                                    | IsNullable             | description                                                                       |
|----------------|-----------------------------------------|------------------------|-----------------------------------------------------------------------------------|
| Id             | string                                  | no                     | {message_id}, example: `01KX6Y4MJQ9512TXYZB2CTHGP5`                               |
| RevisionId     | string                                  | yes                    | Added when the message is updated, deleted, example: `01M1NRXF1QFMZG23FM7A0B74T7` |
| ConversationId | string                                  | no                     | conversation id, example:  `01KX6WMD905AN68KKFWQVDNCHZ`                           |
| SenderId       | string                                  | no                     | user id of the sender                                                             |
| Content        | string                                  | no                     | the content of the message. Empty for a call entry                                |
| Kind           | string                                  | yes                    | `call` for a call entry; null for a text message                                  |
| Call           | object                                  | yes                    | call entries only: `{ CallId, Outcome, DurationSeconds }` (see NOTE below)        |
| RepliedTo      | string                                  | yes                    | the message id this message responds to. Can be null                              |
| Reactions      | array of [user reaction](#UserReaction) | yes                    | array of reaction objects: `{ userId, emoji, createdAt }`                         |
| CreatedAt      | datetime                                | no                     | UTC timestamp                                                                     |
| UpdatedAt      | datetime                                | yes                    | UTC timestamp of the last content edit                                            |
| IsEdited       | boolean                                 | no                     | true if the content has been edited                                               |
| IsDeleted      | boolean                                 | no                     | true if the message has been deleted (soft delete)                                |
| DeletedAt      | datetime                                | yes                    | UTC timestamp of deletion. Null if not deleted                                    |
| Version        | int                                     | no                     | version number, incremented on every content edit                                 |

NOTE: Messages are soft-deleted: `IsDeleted` is set to true and `Content` is cleared, so clients can render a "message deleted" placeholder and replies to the message stay resolvable.

NOTE: Only the sender can edit or delete a message. Both first save the current content as a `mt_doc_messageversiondocument` snapshot `{message_id}:{version}`, then increment `Version` and set a new `RevisionId`, minted when the change is written so that it is saved within moments (the catch-up's safety window relies on that). Two writers that loaded the same version collide on that snapshot id, so the second one fails and retries. Deleting a message the recipient hasn't read lowers their `TotalUnreadMessages`.

NOTE: A call entry records one voice call (see the ADR record-calls-as-chat-timeline-entries). `Outcome` is `completed`, `missed`, `declined`, `busy` or `failed`; `DurationSeconds` is set for completed calls. The sender is the caller. Only Chat.API creates call entries, with an id minted when the call ends; they can't be edited, deleted, reacted to or replied to.

NOTE: Read/delivery state is not stored per message; it is derived from `LastReadMessageId` on the user channel document (see User Channel Document). This avoids rewriting every message document when a user opens a conversation.

NOTE: Adding or removing a reaction does NOT increment `Version` or create a version snapshot; only content edits and deletion are versioned. It does set a new `RevisionId`, so the reconnect catch-up finds it. Each user has at most one reaction per message; reacting again with another emoji replaces it.

NOTE: Message documents use optimistic concurrency. Edits, deletes and reactions load the message and save the whole document, so a change saved in between makes the save fail and the caller retries; without it, two reactions at the same moment could silently drop one.

**Access patterns**
*  **Id**: {message id}. to get a single message.
*  **ConversationId + Id cursor**: to page through the messages in a conversation, newest first (keyset pagination: `ConversationId = ? AND Id < {cursor} ORDER BY Id DESC LIMIT n`).
*  **ConversationId + Id / RevisionId cursors**: the reconnect catch-up from the chat message ADR, batched across conversations in one round trip. Per conversation it returns new messages (`Id` above the id checkpoint) and changed older messages (`RevisionId` above the revision checkpoint, `Id` at or below the id checkpoint). Both checkpoints are first moved back 60 seconds by their ULID timestamp: ids and revision ids are minted before they are saved, and saves can finish out of order, so a change can be saved after a client's checkpoint has passed it. Clients merge by id, so the overlap is harmless. This only holds while every message is saved within 60 seconds of its id being minted: retries of a failed save have to fit in that window, or a client whose checkpoint has already passed the message can miss it. Clients advance their revision checkpoint only from catch-up results, because a page load can return a newer revision without the changes before it. Each set returns at most a limit of messages; if either has more, the conversation is incomplete and the client discards its cached messages for that conversation and reloads its newest page instead.

**indexes**
*  **Id**: primary key
*  **(ConversationId, Id)**: composite secondary index for keyset pagination of a conversation's messages.
*  **(ConversationId, RevisionId)**: composite secondary index for the delta sync's RevisionId branch.

`mt_doc_messageversiondocument`

| Field          | Type     | IsNullable | description                                                        |
|----------------|----------|------------|--------------------------------------------------------------------|
| Id             | string   | no         | {message_id}:{version_id}, example: `01KX6Y4MJQ9512TXYZB2CTHGP5:1` |
| ConversationId | string   | no         | conversation id, example:  `01KX6WMD905AN68KKFWQVDNCHZ`            |
| SenderId       | string   | no         | user id of the sender                                              |
| Content        | string   | no         | the content of the message at this version                         |
| RepliedTo      | string   | yes        | the message id this message responds to. Can be null               |
| CreatedAt      | datetime | no         | UTC timestamp                                                      |
| UpdatedAt      | datetime | yes        | UTC timestamp of the last content edit                             |
| IsEdited       | boolean  | no         | true if the content has been edited                                |
| Version        | int      | no         | version number this snapshot corresponds to                        |

# User Settings Document
Chat-owned settings of one user. The row is created on the first change; a user without one has the defaults. It is
written after loading it, with the `Version` check, so two devices changing the setting at once can't lose a write.

## schema
`mt_doc_usersettingsdocument`

| Field        | Type    | IsNullable | description                                                     |
|--------------|---------|------------|-----------------------------------------------------------------|
| Id           | string  | no         | user id, example: `d9360022-d706-4670-bf05-6c7e0a043732`        |
| ReadReceipts | boolean | no         | whether the user shares and sees read positions. Default `true` |
| Version      | int     | no         | Marten numeric revision                                         |

NOTE: Read receipts are reciprocal. A user sees the peer's read position (the peer's `LastReadMessageId` on the peer's
own channel row) only while both have `ReadReceipts` on. The API returns it as `peer_last_read_message_id`, or null.

**Access patterns**
*  **Id**: load one user's settings, or several at once with the peers of a chat list page.

# Push Subscription Document
A browser that turned on notifications in the web app. A browser profile has one push endpoint, so the endpoint is the
identity: saving an endpoint that another user holds moves it to the caller (the browser signed into another account).
A subscription the push service answers `404` or `410` for is deleted.
A user keeps at most 10 subscriptions: after a save commits, everything past the user's newest 10 by `CreatedAt` is
deleted, and saving an endpoint again refreshes its `CreatedAt`. A deleted user's saves are refused with `403`.

## schema
`mt_doc_pushsubscriptiondocument`

| Field     | Type     | IsNullable | description                                                              |
|-----------|----------|------------|--------------------------------------------------------------------------|
| Id        | string   | no         | lowercase hex SHA-256 of `Endpoint`                                      |
| UserId    | string   | no         | the user the browser is signed in as                                     |
| Endpoint  | string   | no         | the push service URL the browser gave, `https`, at most 2,048 characters |
| P256dh    | string   | no         | the browser's P-256 public key, base64url                                |
| Auth      | string   | no         | the browser's auth secret, base64url                                     |
| CreatedAt | datetime | no         | UTC timestamp of the last save                                           |

**Access patterns**
*  **Id**: save or delete one subscription by its endpoint.
*  **UserId**: every subscription of a message's recipient.

**indexes**
*  **Id**: primary key
*  **UserId**: secondary index.

# Data Deletion (PII)

The Chat Service stores PII only in the Profile document (names, email, phone number, profile picture). Everything else references users by opaque GUIDs.

When the Identity service publishes a **UserDeleted** event, the Chat Service:

1. **Replaces the profile document with a tombstone** (`mt_doc_profiledocument`): every personal field is cleared, `IsDeleted` is set and `Version` takes the UserDeleted event's version. This removes all PII held by the Chat Service. The row is kept rather than deleted so that a late UserCreated or UserUpdated, which carries a lower version, is ignored by the version guard instead of re-creating the profile. In the same transaction the user's push subscriptions (`mt_doc_pushsubscriptiondocument`, whose endpoints and keys reach their browsers) and settings (`mt_doc_usersettingsdocument`) are deleted. A stale event that loses the version guard deletes nothing.
2. **Keeps the user's channel rows** (`mt_doc_userchanneldocument` where `UserId` = deleted user). They hold no PII, only ids, read state and the latest message body, and nothing is hard-deleted.
3. **Keeps conversations and messages intact.** The other participant keeps their conversation history. `Participants` and `SenderId` still contain the deleted user's GUID, which is not PII on its own; clients render it as "Deleted user" when no profile is returned for the id (profile queries never return tombstones).
4. **Message content authored by the deleted user is retained** (including entries in `mt_doc_messageversiondocument`). Messages belong to the conversation, not the account; the same rule chat products generally apply. If a stricter erasure policy is ever required, the follow-up would be to null out `Content` on the deleted user's messages and purge their message version snapshots.

Like profile updates, the deletion handler must be idempotent: receiving UserDeleted for an already-deleted user is a no-op.

Dead-lettered events (`<queue>_error`, `<queue>_skipped` in RabbitMQ) keep their payload, including personal data and message text, and RabbitMQ deletes them 7 days after they are dead-lettered, as Identity deletes dispatched outbox events after 7 days.

The profile sync in Chat.EventProcessor writes the same tombstone when Identity no longer lists a user, at version
`int.MaxValue` so no late event can bring the profile back (`docs/adrs/reconcile-chat-profiles-against-identity.md`).

NOTE: This is why profile change history is not stored in the Chat Service; append-only snapshots of PII would make erasure significantly harder. The Identity service owns user data history and its own deletion obligations.


### UserReaction
| Field          | Type | IsNullable | description |
|----------------|------|------------|-------------|
| UserId         | string | no | user id of the user |
| Emoji          | string | no | the emoji used for the reaction |
| CreatedAt      | datetime | no | UTC timestamp of when the reaction was added |
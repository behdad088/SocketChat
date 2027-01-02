# Record Calls as Chat Timeline Entries

**Status:** Accepted
**Date:** 2027-01-01

## Context

Every voice call should leave a trace in the chat, as in WhatsApp: "📞 Missed voice call" or "📞 Voice call · 4:12"
between the messages and in the chat list. The trace has to:
- reach every device of both people;
- survive reconnects;
- count toward the unread badge when it is a missed call;
- behave during a Postgres outage the way text messages already do.

Text messages get all of that from one pipeline: the Redis pending cache, `MessageCreated`, the EventProcessor's
`PersistMessage`, `MessageProcessed`, and the reconnect catch-up by ULID checkpoints.

## Decision

A call entry is a message with `Kind = "call"`, written through the same pipeline as text.

- **Storage.** `MessageDocument`:
  - `Kind` is `"call"`, or null for text, so existing documents need no migration;
  - `Call` is `{ CallId, Outcome, DurationSeconds }`, where `Outcome` is `completed`, `missed`, `declined`, `busy` or
    `failed`;
  - `Content` is empty;
  - the sender is the caller and the recipient is the callee.
- **Only the server creates entries.** Chat.API publishes one when a call ends (`CallEntryPublisher`). Clients can't
  send a kind, and `MessageCreated` validation rejects call entries with content, a reply target, an unknown outcome
  or a negative duration.
- **The id is minted when the call ends, not when it starts.** The catch-up assumes new messages get newer ULIDs
  (within its 60-second safety window). An entry with an id from the start of a long call could land behind a
  client's checkpoint and never be fetched. So the entry sits in the timeline at the moment the call ended.
- **Unread.** A call entry counts as unread for the callee only when the outcome is `missed` or `busy`: the calls
  they didn't take. `MarkChannelRead`'s recount uses the same rule, so opening the chat never makes the badge jump.
- **Chat list preview.** Each participant's channel row gets `LatestCall` (`{ CallerId, Outcome, DurationSeconds }`)
  when the newest message is a call, and `LatestMessageBody` is empty. A newer text message clears `LatestCall`.
  - The server stores no English text.
  - The client renders the preview from the viewer's side, because the caller sees "No answer" where the callee sees
    "Missed voice call".
- **Entries are fixed.** Editing, deleting, reacting to and replying to a call entry are refused with `not_allowed`.
  A reply is refused once the entry is saved. While it is still pending, the server can't tell it from a text message,
  so the web client never offers Reply on call entries.
- **Push.** A `missed` or `busy` entry pushes "📞 Missed voice call" to an offline callee, through the same notifier
  and tag as messages. Other outcomes push nothing.

### Alternatives considered

- **A separate Calls list**, like WhatsApp's Calls tab. It needs its own document, endpoint, sync and screen, and it
  still doesn't show the call where the conversation happened.
- **No history.** The smallest option, but a missed call leaves no trace once its notification is dismissed.
- **The call id as the message id, from the start of the call.** It would sort the entry where the call began, but
  it breaks the catch-up's ordering assumption for any call longer than the safety window.
- **One call record for every layer.** The storage document, the list preview, the event, the API response and the
  hub notification each have their own small call record, as text messages do. Merging any two would tie two formats
  together: the event and API are snake_case JSON, the hub is camelCase, and Marten stores the documents as they are.

## Consequences

- Sync, the chat list, multi-device delivery, outage handling and read receipts work for call entries with no new
  machinery.
- Every reader of messages must handle `kind`. The API always returns `"text"` or `"call"`, and `call` only for call
  entries, so a client that ignores `kind` shows call entries as empty text messages.
- The unread rule lives in two places, `PersistMessage` and `MarkChannelRead`, and the two must stay in step.

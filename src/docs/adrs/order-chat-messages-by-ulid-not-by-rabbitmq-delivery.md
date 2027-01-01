# Order Chat Messages by ULID, Not by RabbitMQ Delivery

**Status:** Accepted
**Date:** 2027-01-01

## Context

Chat.API publishes every sent message to RabbitMQ as `MessageCreated`. Chat.EventProcessor consumes it and saves it to
Postgres. The question is whether RabbitMQ can be made to stop delivering a newer message before an older one, so
messages are always saved in the order they were sent.

Today nothing a user sees depends on that order:

- The hub pushes `MessageReceived` to both participants as soon as the publish to RabbitMQ succeeds, without waiting
  for the EventProcessor to save the message.
- History, the chat list, reconnect catch-up and the web client all sort by the message id, a ULID minted by the hub.
- A conversation's latest-message fields only move forward: a save overwrites them only when its ULID is greater
  than the stored `LastMessageId` (see `schema.md`).
- Reconnect catch-up moves its checkpoints back 60 s to cover saves that finish late, and the pending cache serves
  any message that is still waiting to be saved.

## What RabbitMQ guarantees

Each rule below is demonstrated by a test in
`Chat.EventProcessor.IntegrationTests/Ordering`, against a real broker.

| Rule | Test |
|---|---|
| Messages published on one channel to one queue come out of it in that order. | `DeliveryOrderTests.OneQueue_OneConsumer_DeliversInPublishOrder` |
| Competing consumers on one queue can finish a newer message first. | `DeliveryOrderTests.CompetingConsumers_CanFinishANewerMessageFirst` |
| One consumer with a prefetch above 1 that handles messages concurrently can too. | `DeliveryOrderTests.PrefetchAboveOne_WithConcurrentHandling_CanFinishANewerMessageFirst` |
| A requeued message goes back to its original position in a classic queue, the head in this test: order is kept, and everything behind it waits. | `RetryOrderTests.RequeuedMessage_GoesBackToTheHead_AndBlocksTheMessagesBehindIt` |
| A delayed retry through a dead-letter exchange puts the failed message at the tail, behind newer ones. | `RetryOrderTests.DelayedRetry_PutsAFailedMessageBehindNewerOnes` |
| With `x-single-active-consumer`, one consumer gets every message; the next takes over only when it leaves. | `PartitionedOrderTests.SingleActiveConsumer_GivesEveryMessageToOneConsumer_UntilItLeaves` |
| A consistent-hash exchange with a single-active queue per partition keeps each key in order and runs partitions in parallel. | `PartitionedOrderTests.ConsistentHash_WithASingleActiveConsumerPerQueue_KeepsEachConversationInOrder` |

The guarantee is order of delivery out of one queue, not order of completion. Anything that lets two messages of a
conversation be handled at the same time, or sends one round again later, can finish them out of order.

## Decision

Keep saving messages with order-tolerant writes and order them by ULID everywhere. Don't make RabbitMQ deliver in
order.

Broker order wouldn't be the order users care about anyway. The ULID is minted on whichever Chat.API instance takes
the send, so two devices of one user, or a resend after a dropped connection, can reach RabbitMQ in a different order
from their ids. Strict delivery would give arrival order, which still isn't ULID order.

### Alternatives considered

- **A single active consumer on the one queue.** Every message is saved in arrival order, but only one
  EventProcessor works at a time and the rest wait idle, so adding instances adds no throughput.
- **A consistent-hash exchange keyed by conversation id, with a single active consumer per queue.** Each
  conversation is ordered and different conversations run in parallel. Throughput is capped by the number of queues,
  however many instances run. A message whose save keeps failing holds up its whole partition, and the compose setup
  needs the `rabbitmq_consistent_hash_exchange` plugin.
- **RabbitMQ super streams.** This option exists, and we chose not to use it. A super stream is a partitioned log,
  read with offsets and replayable, which is RabbitMQ's answer to Kafka. An AMQP client can read a single stream, but
  a single active consumer per partition across a super stream needs the stream protocol, through the separate
  `RabbitMQ.Stream.Client` package and its own port. It is partitioned
  too, with the same single-active-consumer ceiling per partition. A stream has no ack, requeue or dead-lettering, so
  a message that keeps failing is the consumer's own problem. The stream protocol also needs its advertised host and
  port configured before clients can reach a broker inside Docker.
- **Kafka.** Partitions and ordered consumer groups with rebalancing, at the cost of a second broker to run beside
  RabbitMQ.

## Consequences

- Every read path must keep sorting by ULID, and every denormalized "latest" field must keep its ULID guard.
- MassTransit's concurrent prefetch (32) and in-memory retries reorder saves, and that is fine here.
- If a future step has to run strictly in order, a consistent-hash exchange with a single active consumer per
  partition is the ready-made route, and the lab shows how it behaves.

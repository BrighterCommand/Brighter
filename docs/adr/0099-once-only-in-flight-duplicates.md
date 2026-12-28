---
id: 0099-once-only-in-flight-duplicates
title: "Prevent concurrent OnceOnly handling on a shared inbox"
status: Proposed
author:
  - "Irakli Gabisonia"
created: 2026-12-28
summary: "Reserve a request id and context on a shared inbox through handling and recording. Receiving pumps request redelivery when another pipeline holds that claim."
tags:
  - "inbox"
  - "concurrency"
  - "pipeline"
---

# 99. Prevent concurrent OnceOnly handling on a shared inbox

Date: 2026-12-28

## Status

Proposed

## Context

Two copies of the same request can arrive while a handler is still running.
Each checks the inbox before either has stored a record. Both can then perform
the same side effect, even when the inbox enforces unique records.

### Terms

- A **claim** reserves one request id and context key on an inbox instance.
- The **owner** is the pipeline that acquired the claim. It holds the claim
  from before the lookup until the pipeline returns or throws.
- A **completed record** is a request that the inbox has stored successfully.

### Scope

**Parent requirement** [Issue 4846](https://github.com/BrighterCommand/Brighter/issues/4846) describes
the overlap in synchronous and asynchronous pipelines.

**In scope**

- Coordinate `OnceOnly` calls using the same inbox object, including calls
  through different command processors or a mix of sync and async handlers.
- Apply the configured duplicate action to direct calls while the owner holds the claim.
- Keep a received duplicate available for retry on transports that support negative acknowledgement.
- Allow a later delivery to retry after an unsuccessful attempt.

**Out of scope**

- Coordinating separate inbox objects or processes through shared storage.
- Making a handler's external side effects atomic with the inbox write.
- Changing the provider interfaces, schemas or completed replay contract
  described in [ADR 0057](0057-replay-outbox-on-inbox-duplicate.md).

### Two deliveries can both pass the inbox check

| Order | First delivery | Second delivery |
| --- | --- | --- |
| 1 | Finds no completed record | |
| 2 | Starts the handler | Finds no completed record |
| 3 | Continues handling | Starts the handler again |
| 4 | Writes the record | Writes the record |

Even an atomic upsert at step 4 leaves both invocations at step 3 intact.

### The forces

- The completed record must remain available for deduplication and causation replay.
- Different subscribers can legitimately handle the same request under different context keys.
- Waiting for an owner could deadlock a handler that sends its own request again.
- Applications can supply their own inbox providers and control their lifetimes.
- A pump that acknowledges a duplicate before its owner finishes can lose the last chance to retry a failed delivery.

## Decision

**Reserve the request id and context key on the shared inbox instance before checking for a completed record.**

The owner holds the claim through the inbox write. Direct callers apply the
duplicate policy immediately. A receiving pump delays negative acknowledgement
so the transport can redeliver the message. Calls with `OnceOnly` disabled
bypass the claim and continue to handle and store each delivery.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant A as First pipeline
    participant C as Active claims
    participant I as Inbox
    participant H as Handler
    participant B as Second pipeline
    A->>C: Reserve id and context
    C-->>A: Acquired
    A->>I: Check for completion
    I-->>A: No record
    A->>H: Handle request
    B->>C: Reserve same id and context
    C-->>B: Already held
    alt Received message
        B->>B: Delay and request redelivery
    else Direct call
        B->>B: Apply duplicate policy
    end
    alt Handler succeeds
        H-->>A: Return
        A->>I: Record request
    else Handler fails or cancels
        H-->>A: Propagate failure
    end
    A->>C: Release on every exit
```

| Duplicate action | Direct call while another pipeline holds the claim | Owner finds a completed record |
| --- | --- | --- |
| `Throw` | Raise `OnceOnlyException` indicating work in progress | Raise `OnceOnlyException` indicating prior completion |
| `Warn` | Log a warning and return | Log a warning and return |
| `Replay` | Report skipped replay and return | Attempt replay using the recorded causation id |

A claim also covers a lookup or replay already in progress. A competing
replay skips that attempt even if the inbox already holds a completed record.

#### Received messages

The Reactor and Proactor start tracking the mapped request before dispatch.
Each event subscriber shares the outcome through its copy of the request
context. A nested call with a different request cannot mark the delivery.

When a subscriber encounters an active claim, the pump skips acknowledgement
and claim-check cleanup for that delivery. It waits for `DontAckDelay` before
calling `Nack` or `NackAsync`. This applies to `Throw`, `Warn` and `Replay`.
Explicit rejection or deferral by another subscriber keeps its usual precedence.

Contention alone leaves the unacceptable-message and requeue counters unchanged.
On redelivery each subscriber checks its own key. A failed owner leaves the
handler eligible to retry. Completed records follow the configured policy.
For a completed command, `Throw` still raises `OnceOnlyException`. The pump
acknowledges the duplicate and counts the exception towards its configured
unacceptable-message limit. A limit of one stops the pump at that point.

The warning and the `UseInboxHandler Duplicate In Flight` span event identify
contention. `Replay` also records a skipped replay without querying the outbox.

### Where the pieces live

```mermaid
flowchart TB
    subgraph Core["Paramore.Brighter"]
        Sync["UseInboxHandler"] --> Claim["InboxClaim (new)"]
        Async["UseInboxHandlerAsync"] --> Claim
        Sync --> SyncStore["IAmAnInboxSync"]
        Async --> AsyncStore["IAmAnInboxAsync"]
        Claim --> Identity["IAmAnInbox instance"]
        SyncStore --> Identity
        AsyncStore --> Identity
        Claim --> Context["RequestContext"]
        Context --> State["InboxDispatch (new)"]
        Delivery["MessageDelivery"] --> State
    end
    subgraph Activator["Paramore.Brighter.ServiceActivator"]
        Reactor --> Delivery
        Proactor --> Delivery
    end
```

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Claim owner | `InboxClaim` | Reserve and release a key | Doing | Inbox instance, concurrent dictionary |
| Pipeline coordinator | `UseInboxHandler`, `UseInboxHandlerAsync` | Choose the duplicate action or call the next handler | Deciding | Claim, inbox, handler, optional outbox |
| Completion store | `IAmAnInboxSync`, `IAmAnInboxAsync` | Store and find completed requests | Knowing | Inbox provider |
| Delivery coordinator | `MessageDelivery` | Track contention across subscribers | Knowing | Request context, pumps |
| Receiving pump | `Reactor`, `Proactor` | Delay and request redelivery | Doing | Delivery, channel |

#### Claim contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `TryAcquire` | Inbox, request id, context key, optional cancellation token | Claim for the owner, null for a competitor | Cancellation before acquisition |
| `HandleContention` | Context, request, duplicate action, logger | Mark the received delivery or skip a direct duplicate | Direct `Throw` raises `OnceOnlyException` |
| `Dispose` | Owned claim | Release the key once | Repeated disposal has no effect |

#### Handler contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Handle`, `HandleAsync` | Request and optional async cancellation | Handled request or skipped duplicate | Duplicate policy, handler, store and cancellation errors propagate |

#### MessageDelivery contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `BeginDispatch` | Mapped request | Require a handler and bind the delivery to this request object | Null request, repeated dispatch or ended delivery |
| `HasInFlightDuplicate` | None | True once any subscriber reports an active claim for the mapped request | False before dispatch |
| `Dispose` | None | Detach the request and discard pending cleanup | Repeated disposal has no effect |

#### Pump contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Reactor.Run`, `Proactor.Run` | Received message and dispatch outcome | Delay and request redelivery on contention | A failed negative acknowledgement is logged and never followed by an acknowledgement |
| `DontAckDelay` | Delay before releasing a competing delivery | One second by default | Delays outside one through 2,147,483,647 milliseconds fall back to one second for contention |

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| Paramore.Brighter | `InboxClaim` | Internal claim lifetime shared across handler types |
| Paramore.Brighter | Both inbox handlers | Acquire before lookup and dispose on every exit |
| Paramore.Brighter | `MessageDelivery`, `RequestContext`, `PublishRequestContext` | Share the dispatch outcome across subscribers |
| Paramore.Brighter.ServiceActivator | `MessagePump`, `Reactor`, `Proactor` | Back off and negatively acknowledge a competing delivery |
| Paramore.Brighter.Core.Tests | `InFlightOnceOnlyTests` | Coordinate overlapping sends through the command processor |
| Paramore.Brighter.Core.Tests | `InFlightDeliveryTests` | Exercise both pumps with commands and multi-subscriber events |
| Paramore.Brighter.RMQ.Async.Tests | `InboxRedeliveryTests` | Verify RabbitMQ redelivery and recovery after handler failure |

Provider contracts and data formats stay unchanged.

### Technology Choices

#### Why key by inbox identity?

A weak table isolates each inbox object without extending its lifetime.
A single table outside the generic handlers lets both pipelines see the same claims.

#### Why use a concurrent dictionary?

Atomic insertion elects one owner per pair. The owner releases only its own
entry. The key captures the original request id and context at acquisition.

#### Why expose the outcome on MessageDelivery?

The Service Activator owns transport acknowledgement in a separate assembly.
It needs a public way to bind the mapped request and read the outcome after
all subscribers finish. `BeginDispatch` and `HasInFlightDuplicate` provide that
contract without exposing claims or adding members to provider interfaces.

The dispatch outcome travels with subscriber context copies. Only the original
delivery owns claim-check cleanup. A request id alone cannot distinguish a
nested send of a different object carrying the same id.

#### Why delay before releasing the delivery?

Another consumer can immediately receive a message after a negative acknowledgement.
Delaying first prevents a rapid cycle across pumps while the owner is still handling it.

### Implementation Approach

1. Hold the first handler open and dispatch another request through the public command processor.
2. Reserve the key before lookup and release it with a scoped disposable.
3. Exercise failures, cancellation, mixed pipelines and independent keys.
4. Extract duplicate handling from each pipeline while keeping its I/O model.
5. Hold a claim across two delivery attempts and verify redelivery after the owner exits.
6. Verify that RabbitMQ marks the competing message as redelivered and the handler recovers after failure.

## Consequences

### Positive

- Only one matching delivery can enter the handler at a time on the shared inbox.
- A failed lookup, handler or write releases the key so another delivery can check the store.

### Negative

- Each active key takes memory until its owner exits. A stuck handler retains its claim.
- A skipped delivery does not wait to learn whether the owner succeeded.
- Waiting before negative acknowledgement occupies a pump and can reduce throughput.

### Risks and Mitigations

- For direct calls, use `Throw` when the caller must observe contention and retry.
- Negative acknowledgement relies on transport support. The Redis, SQL Server and MQTT consumers implement it as a no-op.
  Check broker retry limits and visibility timeouts before relying on redelivery.
- Event redelivery reaches every subscriber. Give each subscriber a distinct inbox key or make its effects idempotent.
- A crash or failed write after a side effect can allow that effect to run again.
  Use idempotent handlers or a transaction covering the effect and record where available.
- Separate processes can still overlap. A distributed design needs provider support
  for ownership, crash recovery and safe release.

## Alternatives Considered

| Option | Reason for rejection |
| --- | --- |
| Only document the timing window | Leaves concurrent handler calls possible even on one inbox |
| Write a completed record before handling | Can suppress retries after failure and expose unfinished work to replay |
| Wait for the first handler | Risks deadlock on recursive delivery |
| Reserve in persistent storage | Requires provider-specific atomic operations and a recovery policy beyond this scope |

## References

- [Issue 4846 and reproduction](https://github.com/BrighterCommand/Brighter/issues/4846)
- [ADR 0038 on negative acknowledgement](0038-dont-ack-action.md)
- [ADR 0057 on replaying outbox messages](0057-replay-outbox-on-inbox-duplicate.md)
- [ADR 0079 on claim-check cleanup after acknowledgement](0079-claim-check-cleanup-after-acknowledgement.md)
- [In-memory inbox upsert race](../../bugfixes/0072-inmemoryinbox-add-race/bugfix.md)

---
id: 0099-once-only-in-flight-duplicates
title: "Prevent concurrent OnceOnly handling on a shared inbox"
status: Proposed
author:
  - "Irakli Gabisonia"
created: 2026-12-28
summary: "Reserve a request id and context on a shared inbox through handling and recording. Received duplicates wait for the owner and recheck the inbox on the same delivery."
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
- Keep the received duplicate available to handle a failure even on the last broker delivery.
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
duplicate policy immediately. A received duplicate waits inside the affected
subscriber's inbox handler. After acquiring the claim, it checks the inbox
again on the same delivery. Calls with `OnceOnly` disabled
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
        B->>B: Wait for the owner or performer shutdown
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
    opt Received duplicate
        C-->>B: Claim released
        B->>C: Acquire claim or wait for the next owner
        B->>I: Check for completion
        alt Completed
            B->>B: Apply duplicate policy
        else No record
            B->>H: Handle the current delivery
            B->>I: Record on success
        end
        B->>C: Release on every exit
    end
```

| Duplicate action | Direct call while another pipeline holds the claim | Owner finds a completed record |
| --- | --- | --- |
| `Throw` | Raise `OnceOnlyException` indicating work in progress | Raise `OnceOnlyException` indicating prior completion |
| `Warn` | Log a warning and return | Log a warning and return |
| `Replay` | Report skipped replay and return | Attempt replay using the recorded causation id |

A claim also covers a lookup or replay already in progress. A competing
direct call skips replay even if the inbox already holds a completed record.

#### Received messages

The Reactor and Proactor start tracking the mapped request before dispatch.
Each event subscriber shares the outcome through its copy of the request
context. A nested call with a different request cannot mark the delivery.

A subscriber that encounters another delivery's claim waits for its release
and competes for the key again. A new owner may win first. Only the pipeline
that acquires the claim looks up the record. A missing record allows handling
to proceed. A completed record follows the configured duplicate policy.
Other event subscribers keep their own results and do not run again.

Contention alone leaves the broker delivery count, unacceptable-message
count and requeue count unchanged. If the performer stops during a wait,
the pump requests redelivery through `Nack` or `NackAsync` and skips
claim-check cleanup. Explicit rejection or deferral by another subscriber
keeps its usual precedence. Active owners finish independently.

For a completed command, `Throw` still raises `OnceOnlyException`. The pump
acknowledges the duplicate and counts the exception towards its configured
unacceptable-message limit. A limit of one stops the pump at that point.

The warning and the `UseInboxHandler Duplicate In Flight` span event identify
contention. A waiting subscriber can replay only after finding a completed record.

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
| Delivery coordinator | `MessageDelivery` | Share the stop token and interrupted waits across subscribers | Knowing | Request context, pumps |
| Receiving pump | `Reactor`, `Proactor` | Settle the delivery after dispatch | Doing | Delivery, channel |

#### Claim contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `InboxClaim` constructor | Inbox, request, context key, request context, cancellation token | Claim with ownership status | Cancellation before acquisition |
| `CanWait` | Duplicate action and logger | Allow a received duplicate to wait for a different owner | Direct `Throw` raises `OnceOnlyException` |
| `WaitForTurn`, `WaitForTurnAsync` | Contended claim | Acquire the key after release | Shutdown interrupts the wait and caller cancellation propagates |
| `Dispose` | Owned claim | Release the key once | Repeated disposal has no effect |

#### Handler contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Handle`, `HandleAsync` | Request and optional async cancellation | Handled request or skipped duplicate | Duplicate policy, handler, store and cancellation errors propagate |

#### MessageDelivery contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `BeginDispatch` | Mapped request and performer stop token | Require a handler and bind the delivery to this request object | Null request, repeated dispatch or ended delivery |
| `InboxWaitInterrupted` | None | True when shutdown interrupted a subscriber waiting for a claim | False before dispatch |
| `Dispose` | None | Detach the request and discard pending cleanup | Repeated disposal has no effect |

#### Pump contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Reactor.Run`, `Proactor.Run` | Received message and dispatch outcome | Release the delivery if shutdown interrupted a wait | A failed negative acknowledgement is logged and never followed by an acknowledgement |
| `Performer.Stop` | Routing key | Interrupt the claim wait and post a quit message | The active owner continues independently |

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| Paramore.Brighter | `InboxClaim` | Internal claim lifetime shared across handler types |
| Paramore.Brighter | Both inbox handlers | Acquire before lookup and dispose on every exit |
| Paramore.Brighter | `MessageDelivery`, `RequestContext`, `PublishRequestContext` | Share the dispatch outcome across subscribers |
| Paramore.Brighter.ServiceActivator | `MessagePump`, `Reactor`, `Proactor` | Pass the stop token and release a delivery interrupted by shutdown |
| Paramore.Brighter.Core.Tests | `InFlightOnceOnlyTests` | Coordinate overlapping sends through the command processor |
| Paramore.Brighter.Core.Tests | `InFlightDeliveryTests` | Exercise both pumps with commands and multi-subscriber events |
| Paramore.Brighter.RMQ.Async.Tests | `InboxRedeliveryTests` | Verify recovery after handler failure without RabbitMQ redelivery |

Provider contracts and data formats stay unchanged.

### Technology Choices

#### Why key by inbox identity?

A weak table isolates each inbox object without extending its lifetime.
A single table outside the generic handlers lets both pipelines see the same claims.

#### Why use a concurrent dictionary?

Atomic insertion elects one owner per pair. Each competitor observes the same
release task, even if the owner finishes before the pump starts waiting. The
owner removes its entry before signalling release. A new owner for the same key
has a separate signal. The key captures the original request id and context at acquisition.

#### Why expose the outcome on MessageDelivery?

The Service Activator owns transport acknowledgement in a separate assembly.
It passes the performer stop token to `BeginDispatch` and checks
`InboxWaitInterrupted` after subscribers finish. Provider interfaces stay unchanged.

The dispatch outcome travels with subscriber context copies. Only the original
delivery owns claim-check cleanup. A request id alone cannot distinguish a
nested send of a different object carrying the same id.

#### Why wait for claim release?

Azure Service Bus counts each abandonment against its delivery limit. With
Brighter’s default limit of five, abandoning a duplicate every second can
dead-letter it before an eight-second handler fails. Even one abandonment
after release can dead-letter a duplicate on its final allowed delivery.
Keeping the delivery lets the subscriber retry after failure without asking
the broker for another attempt.

### Implementation Approach

1. Hold the first handler open and dispatch another request through the public command processor.
2. Reserve the key before lookup and release it with a scoped disposable.
3. Exercise failures, cancellation, mixed pipelines and independent keys.
4. Extract duplicate handling from each pipeline while keeping its I/O model.
5. Hold the owner while a duplicate arrives and check that each pump settles the same delivery.
6. Verify recovery without RabbitMQ redelivery and with both Azure Service Bus messages on their final delivery.

## Consequences

### Positive

- Only one matching delivery can enter the handler at a time on the shared inbox.
- A failed lookup, handler or write releases the key so another delivery can check the store.

### Negative

- Each active key takes memory until its owner exits. A stuck handler retains its claim.
- Waiting occupies a performer until the owner exits or shutdown interrupts the wait.

### Risks and Mitigations

- For direct calls, use `Throw` when the caller must observe contention and retry.
- Set handler timeouts and size lock renewal or visibility timeouts to cover the wait and processing.
  A broker can redeliver a message if its lock expires.
- On shutdown, returning an interrupted delivery depends on transport support and
  remaining attempts. Redis, SQL Server and MQTT implement negative acknowledgement as a no-op.
- Broker redelivery after shutdown reaches every subscriber. Give each subscriber a distinct inbox key or make its effects idempotent.
- A crash or failed write after a side effect can allow that effect to run again.
  Use idempotent handlers or a transaction covering the effect and record where available.
- Separate processes can still overlap. A distributed design needs provider support
  for ownership, crash recovery and safe release.

## Alternatives Considered

| Option | Reason for rejection |
| --- | --- |
| Only document the timing window | Leaves concurrent handler calls possible even on one inbox |
| Write a completed record before handling | Can suppress retries after failure and expose unfinished work to replay |
| Periodically abandon a received duplicate | Can exhaust broker delivery attempts before the owner exits |
| Wait inside a direct handler call | Risks deadlock on recursive delivery |
| Reserve in persistent storage | Requires provider-specific atomic operations and a recovery policy beyond this scope |

## References

- [Issue 4846 and reproduction](https://github.com/BrighterCommand/Brighter/issues/4846)
- [ADR 0038 on negative acknowledgement](0038-dont-ack-action.md)
- [ADR 0057 on replaying outbox messages](0057-replay-outbox-on-inbox-duplicate.md)
- [ADR 0079 on claim-check cleanup after acknowledgement](0079-claim-check-cleanup-after-acknowledgement.md)
- [In-memory inbox upsert race](../../bugfixes/0072-inmemoryinbox-add-race/bugfix.md)

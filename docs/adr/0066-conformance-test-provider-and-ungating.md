---
id: 0066-conformance-test-provider-and-ungating
title: "Conformance-Test Provider Interface Extension and Capability-Gate Retirement"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-07-18
summary: "A transport proves conformance by implementing one generated provider interface (subscriptions with explicit dead-letter and invalid-message routing keys, single-receive dead-letter and invalid-channel reads that return MT_NONE when empty, and a RejectionMetadataKeys record naming the transport's own metadata keys), and the generator runs every canonical behaviour against it: the HasSupportToDelayedMessages, HasSupportToDeadLetterQueue and HasSupportToRequeue gates are retired, and the suite asserts observable outcomes, never the mechanism that produced them."
tags:
  - "test-generation"
  - "testing"
  - "message-rejection"
  - "dead-letter-queue"
---

# 0066. Conformance-Test Provider Interface Extension and Capability-Gate Retirement

Date: 2026-07-18

## Status

Accepted

## Context

Brighter promises the same channel and producer behaviour on every transport. A rejected message goes to a dead-letter or invalid-message channel. A requeue with a delay is not redelivered before the delay. A delayed send arrives after its delay. A nacked message is redelivered. A rejected message carries rejection metadata. Some transports keep these promises natively, and others keep them through Brighter's fallbacks, such as a Brighter-managed dead-letter queue or the producer's scheduler.

The messaging-gateway test generator ([ADR 0037](0037-add-messaging-gateway-generated-test.md)) is where a transport proves it keeps these promises. Before this ADR, the generator could not prove them. Capability flags switched the tests off per transport, and the provider interface that each transport implements could not express a dead-letter channel, an invalid-message channel or the transport's metadata key names.

### Terms

- **Canonical behaviour** — one universal obligation the generated suite asserts on every transport, such as "reject with delivery error goes to the DLQ". Each has an FR identifier and a column in the conformance ledger. `CanonicalBehaviours.cs` in the generator maps each canonical template to its column.
- **Gateway configuration** — one entry in a test project's `test-configuration.json`. The generator renders the suite once per gateway configuration, so one transport project can carry several (AWS has SQS Standard, SQS FIFO, SNS Standard and SNS FIFO).
- **Provider** — the hand-written class in each transport test project that implements the generated provider interface for one gateway configuration.
- **Conformance ledger** — see [ADR 0067](0067-conformance-rollout-and-deferral-governance.md).

### Scope

**Parent requirement:** [specs/0036-universal-transport-conformance-tests/requirements.md](../../specs/0036-universal-transport-conformance-tests/requirements.md)

**In scope:**

- FR-1 — the provider interface: dead-letter and invalid-message routing keys on `CreateSubscription`, the invalid-channel read, the read contract, and `RejectionMetadataKeys`.
- FR-10, FR-11, OOS-1 — no capability flag gates a canonical behaviour, and the three delay, DLQ and requeue gates are retired.
- NFR-3 — the suite asserts the observable outcome, not the mechanism. FR-3 (scheduler-delegation testing) is withdrawn and folded into FR-2.
- FR-12, FR-19 — the legacy gated templates are deleted, not repaired.
- FR-20 — a transport that joins later implements the same interface directly.

**Out of scope:**

- The conformance ledger, the deferral marker, the deferral rules and the rollout order. [ADR 0067](0067-conformance-rollout-and-deferral-governance.md) decides these.
- What each canonical behaviour asserts. The requirements define this, on top of the runtime contracts in `0047-message-rejection-routing-strategy`, `0037-universal-scheduler-delay` and `0045-provide-dlq-where-missing`.
- The requeue-count budget and the handled count on a rejected copy. [ADR 0077](0077-delivery-count-contract.md) decides these.
- Supplementary per-transport tests of a native mechanism (OOS-2).

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| **0066** *(this one)* | what a transport supplies to the generated suite, and that no flag can switch a canonical behaviour off |
| 0067 | how per-configuration conformance is recorded, and when a non-conformance may be deferred |

Every transport runs every canonical behaviour, and a transport that does not yet conform says so in the ledger, never in a flag.

### Capability flags hid non-conformance

| Flag | Gated templates whose name contains | What the flag claimed to model |
| --- | --- | --- |
| `HasSupportToDelayedMessages` | `delayed_message`, `with_delay` | the broker delays natively |
| `HasSupportToDeadLetterQueue` | `dead_letter_queue` | the broker has a native DLQ |
| `HasSupportToRequeue` | `requeuing` | the broker can requeue |

The table shows the defect. Each flag modelled a native capability, but each gated behaviour is a Brighter obligation that every transport must meet, natively or through a fallback. `Reject` and `Requeue` are on `IAmAChannelSync` and `IAmAChannelAsync` for every transport.

The declared values tracked what kept the suite green, not what the gateway did. Kafka, whose hand-written suite was the model for the canonical templates, declared all three flags `false`. PostgreSQL declared `HasSupportToDeadLetterQueue: false` although `0041-postgres-dlq-brighter-managed` gives it a Brighter-managed DLQ.

`SkipTest` also matched filename substrings. A template whose name contained both `requeuing` and `with_delay` was gated twice, and a new canonical template could be switched off by an accident of naming.

### The forces

- Every transport must prove the same obligations, so one generated suite must run on all of them.
- The rejection metadata key names differ by transport, and the difference is more than casing. Kafka stamps `OriginalType` and Redis and SQS stamp `originalMessageType`. Only the set of meanings is universal.
- Constraint C-2 forbids a shared core type for those key names.
- Only six gateways implement `IAmAChannelFactoryWithScheduler`. Giving a scheduler seam to the rest is a public runtime API change, which C-1 forbids.
- A test must be able to assert that a message did *not* arrive on a destination, uniformly across transports.
- A generated test must not hard-code any transport's DLQ naming or key strings.
- A transport that dead-letters natively, such as RabbitMQ through a dead-letter exchange, moves the original message untouched and cannot stamp metadata on it.

## Decision

**A transport proves conformance by implementing one generated provider interface, and the generator runs every canonical behaviour against that provider with no capability flag able to switch the behaviour off.**

The provider is the only place that knows the transport. The generated test knows only the provider interface, so one template serves every transport. The tests assert what a user can observe, such as "the message is not redelivered before the delay and is redelivered after it", and never which mechanism produced it. The `HasSupportToDelayedMessages`, `HasSupportToDeadLetterQueue` and `HasSupportToRequeue` gates are removed, and no `HasNative*` flag replaces them. A transport joins the suite by adding a `test-configuration.json` entry and writing a provider against this interface; [the new-transport guide](../guides/transport-conformance-new-transport.md) walks through the steps.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant G as Generator
    participant T as Generated test
    participant P as Provider
    participant B as Transport gateway

    G->>G: read test-configuration.json, one entry per gateway configuration
    G->>T: render every canonical template, Reactor and Proactor
    T->>P: CreateSubscription(routingKey, channelName, makeChannel, deadLetterKey, invalidKey)
    T->>P: CreateProducer and CreateChannel
    T->>B: send, receive, then Reject with a reason
    loop bounded retry, owned by the test
        T->>P: GetMessageFromDeadLetterQueue(subscription)
        P->>B: one bounded receive
        P-->>T: the message, or MT_NONE
    end
    T->>P: RejectionMetadataKeys
    T->>T: assert arrival, then assert metadata if the keys are not empty
```

Three rules hold the suite together, and each one shows in the diagram:

- **The test chooses the destinations.** `CreateSubscription` receives the dead-letter and invalid-message routing keys from the test. Both null means neither destination, and one set means only that destination. The provider holds no hidden DLQ-naming rule.
- **The test owns the retry.** A provider read makes one bounded receive and returns. The test wraps every "the message arrives" assertion in a bounded retry loop with a stated interval and ceiling. An "the message does not arrive" assertion is a single bounded receive.
- **The provider owns the key names.** A test reads `provider.RejectionMetadataKeys.OriginalTopic` and never a literal key string.

### Where the pieces live

```mermaid
flowchart LR
    subgraph GEN["tools/Paramore.Brighter.Test.Generator"]
        TPL["Templates/MessagingGateway: Reactor, Proactor, Shared"]
        MGG["MessagingGatewayGenerator"]
    end
    subgraph TP["tests/Paramore.Brighter.{Transport}.Tests"]
        CFG["test-configuration.json"]
        PRV["{Transport}MessageGatewayProvider, hand-written"]
        OUT["Generated: provider interfaces, RejectionMetadataKeys, tests"]
    end
    subgraph SRC["src/Paramore.Brighter.MessagingGateway.{Transport}"]
        GW["consumer, producer, channel factory"]
    end
    CFG --> MGG
    TPL --> MGG
    MGG --> OUT
    PRV -- implements --> OUT
    PRV --> GW
    OUT --> GW
```

Dependencies point from the test project to the gateway. The runtime assemblies under `src/` know nothing of the generator or the provider.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Builds this transport's test fixtures | `{Transport}MessageGatewayProvider` (hand-written, implements `IAmAMessageGatewayReactorProvider` and `IAmAMessageGatewayProactorProvider`) | creates publications, subscriptions, producers and channels; reads the dead-letter and invalid destinations; cleans up | doing | transport gateway, generated test |
| Names this transport's metadata keys | `RejectionMetadataKeys` (generated record) | knows the key strings the gateway stamps; declares whether the gateway stamps metadata at all | knowing | provider, generated test |
| Asserts one canonical behaviour | generated test | drives the behaviour through the provider; owns the retry loop; asserts the observable outcome | doing | provider |
| Chooses which templates render | `MessagingGatewayGenerator.SkipTest` | applies the flags that remain, none of which matches a canonical template | deciding | `MessagingGatewayConfiguration` |

The split that matters most is between the provider and the test. The provider knows the transport and does nothing that decides an outcome. The test decides the outcome and knows nothing about the transport.

#### The provider interface

```csharp
public interface IAmAMessageGatewayReactorProvider
{
    RoutingKey GetOrCreateRoutingKey([CallerMemberName] string testName = null!);
    ChannelName GetOrCreateChannelName([CallerMemberName] string testName = null!);
    {{ Publication }} CreatePublication(RoutingKey routingKey, OnMissingChannel makeChannels = OnMissingChannel.Create);
    {{ Subscription }} CreateSubscription(RoutingKey routingKey, ChannelName channelName, OnMissingChannel makeChannel,
        RoutingKey? deadLetterRoutingKey = null, RoutingKey? invalidMessageRoutingKey = null);
    IAmAMessageProducerSync CreateProducer({{ Publication }} publication);
    IAmAChannelSync CreateChannel({{ Subscription }} subscription);
    void CleanUp(IAmAMessageProducerSync? producer, IAmAChannelSync? channel, IEnumerable<Message> messages);
    Message GetMessageFromDeadLetterQueue({{ Subscription }} subscription);
    Message GetMessageFromInvalidChannel({{ Subscription }} subscription);
    RejectionMetadataKeys RejectionMetadataKeys { get; }
}
```

`IAmAMessageGatewayProactorProvider` mirrors this interface. `CreateProducerAsync`, `CreateChannelAsync` and the two reads are async, return `Task`, and take a `CancellationToken`. `CreateSubscription` builds configuration only, so it stays synchronous. Parity matters because the sync and async gateway paths are distinct code.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `CreateSubscription` | routing key, channel name, `OnMissingChannel`, optional dead-letter key, optional invalid-message key | a subscription configured with exactly the destinations given | none specific |
| `GetMessageFromDeadLetterQueue`, `GetMessageFromInvalidChannel` | the subscription | the message, or a message whose `Header.MessageType` is `MT_NONE` when one bounded receive finds nothing or the subscription does not configure that destination | never throws on an empty or unconfigured destination; never loops or sleeps |
| `RejectionMetadataKeys` | none | the key strings this transport's gateway stamps, or all empty strings | none |
| `CleanUp` | producer, channel, sent messages | releases broker resources the test created | must tolerate null producer or channel |

#### `RejectionMetadataKeys`

```csharp
public sealed record RejectionMetadataKeys(
    string OriginalTopic,       // Kafka "OriginalTopic"      | Redis, SQS "originalTopic"
    string OriginalType,        // Kafka "OriginalType"       | Redis, SQS "originalMessageType"
    string RejectionReason,     // Kafka "RejectionReason"    | Redis, SQS "rejectionReason"
    string RejectionMessage,    // Kafka "RejectionMessage"   | Redis, SQS "rejectionMessage"
    string RejectionTimestamp)  // Kafka "RejectionTimestamp" | Redis, SQS "rejectionTimestamp"
{
    public bool StampsRejectionMetadata => !string.IsNullOrEmpty(RejectionReason);
}
```

The template `Templates/MessagingGateway/Shared/RejectionMetadataKeys.cs.liquid` emits the record once per gateway configuration, into the parent namespace `{{ Namespace }}.MessagingGateway{{ Prefix }}`. The Reactor and Proactor namespaces both sit under that parent, so both see one type.

A provider fills the record in one of two ways, and never mixes them:

- **All keys filled.** The gateway stamps rejection metadata, and the provider returns the exact strings it stamps. A new transport supplies its own strings and does not assume Kafka's or SQS's casing.
- **All keys empty.** The gateway dead-letters through a native broker mechanism and moves the message untouched. `StampsRejectionMetadata` is then `false`, and the reject templates assert arrival at the destination but skip the metadata assertions. Empty keys are a declaration about the gateway, not a default for an unfinished provider. `RejectionMetadataContractAudit` fails a provider whose keys are partly filled, and it fails a routing-only provider whose FR-8 ledger cell claims conformance without a declared relaxation.

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `Paramore.Brighter.Test.Generator` | provider interface templates (Reactor, Proactor) | dead-letter and invalid-message routing keys replace `bool setupDeadLetterQueue`; adds `GetMessageFromInvalidChannel` and `RejectionMetadataKeys` |
| `Paramore.Brighter.Test.Generator` | `Shared/RejectionMetadataKeys.cs.liquid` | new; a `Shared/` template directory emitted once per gateway configuration |
| `Paramore.Brighter.Test.Generator` | `MessagingGatewayGenerator.SkipTest` | the three gate branches removed |
| `Paramore.Brighter.Test.Generator` | `MessagingGatewayConfiguration` | `HasSupportToDelayedMessages`, `HasSupportToDeadLetterQueue` and `HasSupportToRequeue` removed |
| each transport test project | `{Transport}MessageGatewayProvider` | implements the new members |
| each transport test project | `test-configuration.json` | the three keys removed |

The public runtime API under `src/` does not change (C-1). No consumer constructor gains a scheduler parameter. The flags that gate behaviours outside the canonical set — `HasSupportToPublishConfirmation`, `HasSupportToValidateBrokerExistence` and `HasSupportToValidateInfrastructure` — stay.

### Technology Choices

#### Why a record of key names, not a string-keyed dictionary

The set of meanings is fixed and known when the template is written. Named members give discoverable, refactor-safe call sites, and an omitted member is a compile error rather than a failed lookup at run time. A dictionary would bring back the stringly-typed access the design principles reject.

#### Why the key names live in the generated test namespace, not in Brighter core

The key names belong to each transport's gateway, and they differ in name as well as in casing. A core type would imply one canonical key set that no gateway actually stamps, and C-2 forbids it. The provider owns the names and the record carries them.

#### Why a read makes one receive and does not retry

The generated test sets the retry ceiling and the poll interval, where a reader can see them. A read that retried internally would overrun that ceiling, so the test's own loop would never run a second time. An internal retry would also make every "does not arrive" assertion wait for the full ceiling on every run. `DeadLetterPollContractAudit` fails any provider read that contains a loop or a sleep.

#### Why there is no scheduler member

A scheduler member would let a test prove that a delayed requeue went through the scheduler rather than through native delay. That is a question about mechanism, and the suite exists to prove the outcome (NFR-3). The seam also exists on only six gateways (Kafka, MQTT, MSSQL, Redis, RMQ.Async and RMQ.Sync). The other gateways either delay natively, such as SQS through `ChangeMessageVisibility`, or did not honour the delay, which the outcome test catches. The hand-written Kafka test `When_kafka_consumer_requeues_with_delay_should_use_scheduler.cs` remains the model for a per-transport mechanism test under OOS-2.

#### Why a pump-owned behaviour drives a real pump

The message pump enforces the requeue budget: `Reactor` and `Proactor` call `HandledCountReached`, and `Channel.Requeue` counts nothing. A template that calls `Requeue` on the channel can only prove a broker's native redrive, which is a mechanism test. A canonical behaviour that the pump owns is therefore asserted by driving a real pump (`ConformanceDeferredPump`), as [ADR 0077](0077-delivery-count-contract.md) does for requeue-count exhaustion.

### Implementation Approach

The migration ran as an interface change followed by steps A to C. The order existed so that the generated suite only ever gained tests that the spec wanted.

1. **Interface change — extend the interfaces.** Replace `bool setupDeadLetterQueue` with the two routing-key parameters, and add the invalid-channel read and `RejectionMetadataKeys`. Regenerate every provider-interface copy in the same change. The old exhaustion template passed the flag positionally, as a bare `true`, so a search for the parameter name missed its generated copies, and its `.liquid` source had to be edited too.
2. **Step A — narrow the gates.** `SkipTest` consulted the three gates only for a closed list of the four legacy templates. Every other template generated for every configuration from its first merge, whatever the flags said.
3. **Step B — build the canonical set and fix the transports.** [ADR 0067](0067-conformance-rollout-and-deferral-governance.md) sequenced this step.
4. **Step C — delete, then retire.** Delete the four legacy templates in both variants and their generated copies. Then remove the gate branches, the configuration properties and the `test-configuration.json` keys. Removing a key first would have ungated the legacy template it suppressed.

Implementation notes — three mechanical facts about the generator that cost time during the rollout:

- A per-project regenerate needs `--framework net10.0`, because the generator multi-targets. `generate-test.sh` already pins it.
- The generator test project disables xUnit parallelization. Tests that write a template into the shared build-output `Templates/` directory otherwise race the tests that enumerate it.
- A repository-wide grep that asserts a token is absent also matches the audit tests that name that token. Scope such greps to providers, templates, generated copies and the ledger.

## Consequences

### Positive

- Every transport and both pump variants run the same canonical behaviours, so adding or changing a transport proves conformance rather than relying on hand-written duplicates.
- A canonical template can be written without any transport's key strings or DLQ naming.
- No flag can make a non-conforming transport look green, and no configuration carries a misleading capability value.
- Metadata assertions are refactor-safe across the divergent Kafka, Redis and SQS key names.
- One delayed-requeue behaviour (FR-2) replaces two overlapping templates.

### Negative

- Every provider had to implement the wider interface. A transport that cannot yet supply a destination or a key set shows as a failing test, which [ADR 0067](0067-conformance-rollout-and-deferral-governance.md) records.
- The universal suite cannot show which mechanism a transport uses for a delay. A gateway could switch from scheduler fallback to native delay and stay green, provided the delay still holds. A gateway that stops delaying fails, because the test asserts no redelivery before the delay.
- A native-dead-letter transport proves routing only. Its rejection metadata is not asserted, because its gateway stamps none.
- Removing the three properties broke `MessagingGatewayConfiguration` and the `test-configuration.json` schema, and replacing the `bool` broke `CreateSubscription`. Any tooling that read those keys or called that signature had to change.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| A canonical behaviour fails on a transport that the flags used to hide | Intended. The ledger records it as `Fixed` or as a governed deferral ([ADR 0067](0067-conformance-rollout-and-deferral-governance.md)); a bare `Skip` fails the audit |
| A delay or redelivery assertion is flaky | Bounded retry loops in the generated test (NFR-2) |
| A provider drifts from the interface | The interface is generated and compiled against every provider, so drift is a build break |
| A provider read retries internally and hides the test's ceiling | `DeadLetterPollContractAudit` |
| A provider returns empty keys by omission and gets routing-only checks | `RejectionMetadataContractAudit` |
| A new flag in `SkipTest` matches a canonical template by substring | Check every new substring against the canonical template names in `CanonicalBehaviours.cs` |

## Alternatives Considered

**1. Keep the three flags and correct their values.** The flags stay, with honest values. **Rejected because** the behaviours are obligations, not optional features. A per-transport switch models them wrongly whatever its value, and OOS-1 excludes it.

**2. A string-keyed dictionary of metadata key names.** **Rejected because** call sites become stringly-typed and nothing proves the set is complete. The record makes an omitted key a compile error.

**3. A shared core `RejectionMetadataKeys` type in `src/Paramore.Brighter`.** **Rejected because** the names differ per transport, and a core type would imply a canonical key set that no gateway stamps. C-2 forbids it.

**4. Emit `RejectionMetadataKeys` into both the Reactor and Proactor namespaces.** **Rejected because** that produces two distinct types with the same name, so no helper can serve both variants.

**5. A provider read that polls with a bounded retry.** This was the original contract. **Rejected because** it hides the ceiling from the test, defeats the test's own retry loop, and makes every absence assertion wait for the full ceiling.

**6. A scheduler-delegation test in the universal suite.** **Rejected because** it asserts mechanism, which NFR-3 and OOS-1 exclude, and it fails by design on every gateway without the scheduler seam. Adding the seam is a public API change that C-1 forbids. It remains OOS-2 work for the six gateways that have the seam.

**7. Require rejection metadata from native-dead-letter transports.** **Rejected because** it forces every such transport into a re-publish path that it does not otherwise need. FR-5, the separate invalid channel, is a routing requirement and is not relaxed.

**8. Fix the `with_delay` template in place.** **Rejected because** the canonical FR-2 template is stronger: it passes a real delay and uses a bounded retry. A repaired copy would duplicate it.

**9. Retire the gates first, then fix the fallout.** **Rejected because** removing the gates first ungates the four legacy templates onto every configuration. Those are the tests this spec replaces, and they would land red on transports not yet fixed.

## References

- Requirements: [specs/0036-universal-transport-conformance-tests/requirements.md](../../specs/0036-universal-transport-conformance-tests/requirements.md)
- Decision log: [specs/0036-universal-transport-conformance-tests/decision-log.md](../../specs/0036-universal-transport-conformance-tests/decision-log.md)
- Guides: [adding a transport](../guides/transport-conformance-new-transport.md), [adding a behaviour](../guides/transport-conformance-new-behaviour.md)
- Related ADRs:
  - [0067-conformance-rollout-and-deferral-governance](0067-conformance-rollout-and-deferral-governance.md) — sibling. Records per-configuration conformance and governs deferral.
  - [0037-add-messaging-gateway-generated-test](0037-add-messaging-gateway-generated-test.md) — created the generator and `MessagingGatewayConfiguration`; this ADR extends its provider interfaces and retires three of its flags.
  - [0077-delivery-count-contract](0077-delivery-count-contract.md) — the requeue-count budget, asserted by the pump-driven FR-23 behaviour.
  - `0047-message-rejection-routing-strategy` — the `Reject` fallback ladder and origin metadata that the reject behaviours assert.
  - `0037-universal-scheduler-delay`, `0039-transport-scheduler-wiring` — delayed requeue through `IAmAMessageScheduler`, and the opt-in channel-factory seam that only six gateways implement.
  - `0045-provide-dlq-where-missing` — Brighter-managed dead-letter and invalid-message channels.
  - Per-transport DLQ ADRs: `0038-aws-sqs-dlq-direct-send`, `0039-redis-dlq-brighter-managed`, `0040-mssql-dlq-brighter-managed`, `0041-postgres-dlq-brighter-managed`, `0042-rocketmq-dlq-brighter-managed`, `0043-mqtt-dlq-brighter-managed`, `0046-kafka-dlq-producer-for-requeue`.

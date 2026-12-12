---
id: 0093-user-defined-wire-message-mapping
title: "User-defined wire message mapping"
status: Proposed
author:
  - "Irakli Gabisonia"
created: 2026-12-10
summary: "Publications and subscriptions can share immutable field bindings that place Brighter metadata in broker attributes, application bag entries or JSON body paths after producer trace propagation and restore it on receive."
tags:
  - "message-mapping"
  - "transports"
  - "observability"
---

# 93. User-defined wire message mapping

Date: 2026-12-10

## Status

Proposed

## Context

Brighter can store a message in the outbox before the producer span exists. At dispatch, each messaging gateway chooses how the completed trace context appears on the wire. A partner using a different header name can receive the payload successfully and still lose its trace.

### Terms

- A wire binding pairs a Brighter field with the location a partner writes and reads.
- The bag is Brighter's dictionary of additional message headers. A gateway may carry it as an object or flatten its entries into broker headers.
- Settlement acknowledges, retries or rejects the broker delivery using its receipt, lock or offset.

### Scope

- Provide startup configuration on publications and subscriptions for the sending and receiving directions. [Feature request](https://github.com/BrighterCommand/Brighter/issues/4170)
- Cover native attributes where the protocol supports them, named bag entries and string properties in JSON object bodies.
- Preserve default encodings for existing deployments and the broker identities required for settlement.

### Propagating a trace across a partner boundary

| Point | Data available |
| --- | --- |
| Request mapping | The application request and the Brighter message to persist |
| Gateway dispatch | The outbox message, producer trace context and destination protocol |
| Gateway receive | The partner packet, protocol headers and broker settlement identity |

### The forces

- Different subscribers can use different field names for the same context.
- A broker may share one namespace between bag entries and native attributes, or supply only a payload.
- During a rollout, existing messages can be waiting in the outbox or on a broker.

## Decision

**Configure bidirectional field bindings on the gateway endpoints and apply them when encoding or decoding each delivery.**

A single immutable mapping can be shared between a publication and a subscription. Each gateway owns the protocol representation and validates its supported destinations.

### The mechanism, end to end

| Step | Effect |
| --- | --- |
| Deposit | The request mapper produces the ordinary Brighter outbox message. |
| Dispatch | The producer propagates its trace, projects the configured fields on a private copy and encodes the packet. |
| Receive | The gateway restores configured fields before the message reaches the application. A missing alias retains the decoded default. |
| Settle | The gateway acknowledges the original delivery. Republish-based retries use the configured writer. |

### Where the pieces live

```mermaid
flowchart LR
    subgraph Core["Paramore.Brighter"]
        Endpoint["Publication and Subscription"] --> Rules["WireMessageMapping"]
        Rules --> Fields["WireField and WireTarget"]
        Json["JsonWireMessage"] --> Rules
    end
    subgraph Packages["Messaging gateway packages"]
        Native["Native header encoders and decoders"]
        Payload["Single-payload encoders and decoders"]
    end
    Native --> Rules
    Payload --> Json
```

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Field binding | WireField, WireTarget | Identify the source and partner destination | Knowing | WireMessageMapping |
| Mapper | WireMessageMapping | Project a private message, restore fields, reject conflicting rules | Doing, deciding | Message, gateway encoder and decoder |
| Payload codec | JsonWireMessage | Carry the application JSON and the remaining delivery metadata in one payload | Doing | WireMessageMapping, single-payload gateways |

#### Binding contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| Map | A field and destination | A new immutable set of bindings | Duplicate source or overlapping destination |
| Write | A Brighter message after trace propagation | A projected message and any native attributes | Unrepresentable target or incompatible JSON body |
| Read | A decoded message and partner metadata | A message with restored fields | Invalid value for a configured field |

#### Where each type is touched

Core publications and subscriptions expose the mapping. Each protocol package applies its own native header, payload and settlement conventions. The outbox continues to persist Brighter messages and the request mapper continues to translate application requests.

### Technology Choices

#### Why share a typed C# declaration?

A field name and a destination express a common interoperation contract in both directions. Typed bindings can be validated at configuration time and do not require a parser for a second language. Native callbacks cover cases that need an SDK property or custom payload codec.

### Implementation Approach

1. Define source fields, destination types and projection in the core library.
2. Bind the projection and restoration to gateway dispatch, receive and republish paths.
3. Exercise one-sided foreign messages, legacy envelopes, broker settlement, and redelivery against the transport implementations.

## Consequences

### Positive

A partner can move a trace field without replacing its request mapper. The reader can be deployed ahead of the writer.

### Negative

Projecting JSON body fields requires an object payload and incurs parsing cost. On single-payload transports, a writer with a body rule reserves the top-level property `$brighter` for versioned delivery metadata.

### Risks and Mitigations

Required routing values also retain their canonical representation. Gateways reject aliases that could corrupt settlement state. Native limits still apply, including the ten attributes available for raw SNS-to-SQS delivery.

## Alternatives Considered

A request transform runs before the producer span exists and cannot choose a broker attribute. Replacing the entire encoder and decoder for a one-field rename makes each application responsible for protocol defaults, retries and settlement. Both limitations favor per-field bindings for routine interoperability.

## References

- [User-defined wire message mapping](https://github.com/BrighterCommand/Brighter/issues/4170)
- [Wire mapping usage and transport conventions](../guides/wire-message-mapping.md)

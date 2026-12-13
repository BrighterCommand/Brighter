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

**Parent requirement.** A partner must be able to receive and return the producer trace and other metadata using its own field conventions. [Issue #4170](https://github.com/BrighterCommand/Brighter/issues/4170)

**In scope**

- Configure the publication and subscription independently so readers can accept legacy deliveries during rollout.
- Bind textual metadata to native attributes, bag entries or properties in a JSON object.
- Retain the original broker delivery for acknowledgement, retry and rejection.
- Provide native callbacks for SDK properties and partner codecs that a field binding cannot express.

**Out of scope**

- Application body schema transformations belong to the request mapper. Bindings carry metadata as strings.
- CloudEvents structured encoding, outbox storage and trace propagation continue to use their existing contracts. [CloudEvents support](./0008-support-cloud-events.md)
- Configuring a publication-side invalid-message destination requires a separate decision. The receive-side routing precedent is [ADR 0047](./0047-message-rejection-routing-strategy.md).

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

Ship both the typed declaration and optional native callbacks. Most partners can share a declaration between reader and writer. A custom binary codec or SDK-specific property needs an escape hatch at the same boundary. Using a callback leaves routing, delivery confirmation and settlement under gateway control.

A single immutable mapping can be shared between a publication and a subscription. Each gateway owns the protocol representation and validates its supported destinations.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant CP as CommandProcessor
    participant OB as Outbox
    participant M as OutboxProducerMediator
    participant P as Gateway producer
    participant W as WireMessageMapping
    participant C as MapToWire
    participant B as Broker
    CP->>OB: Deposit the ordinary Brighter message
    M->>OB: Read outstanding messages
    M->>P: Send message
    P->>P: Propagate producer trace
    opt Declaration
        P->>W: Write original message
        W-->>P: Private projection and attributes
    end
    P->>P: Encode packet
    opt Native writer
        P->>C: Original message and prepared packet
        C-->>P: Completed packet
    end
    alt Packet representable
        P->>B: Publish
        B-->>M: Confirmation through gateway
        M->>OB: Mark dispatched
    else Deterministic encoding failure
        P-->>M: WireMappingException
        M->>M: Log row ID and topic, continue sweep
    end
```

```mermaid
sequenceDiagram
    participant B as Broker
    participant C as Gateway consumer
    participant F as MapFromWire
    participant W as WireMessageMapping
    participant P as Message pump
    B->>C: Packet and original delivery identity
    opt Native reader
        C->>F: Native input
        F-->>C: Normalized packet or Brighter message
    end
    C->>C: Decode normalized packet when needed
    opt Declaration
        C->>W: Restore aliases using decoded defaults
        W-->>C: Restored message
    end
    C-->>P: Delivery carrying original settlement identity
    alt Mapping failed
        P->>C: Reject unacceptable delivery
        C->>B: Route or reject original
    else Handler requests retry
        P->>C: Requeue original
        C->>B: Redeliver or republish to physical destination
    else Handler succeeded
        P->>C: Acknowledge
        C->>B: Settle original delivery
    end
```

```mermaid
flowchart TD
    A{Declarative rules?} -->|No| B[Default encoder]
    A -->|Yes| C{Native attribute transport?}
    C -->|Yes| D[Project and encode headers, bag and body]
    C -->|No| E{Body rule?}
    E -->|No| F[Existing envelope with projected bag]
    E -->|Yes| G["Application object plus $brighter v1"]
    B --> H[Apply native writer if configured]
    D --> H
    F --> H
    G --> H
```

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
| Native callback | MapToWire, MapFromWire | Adapt an SDK packet or supply a foreign payload decoder | Doing | Endpoint, default codec |
| Protocol validator | WireMappingPlan, JsonWireMessage.Validate, AwsWireAttributes, RmqWireMessage | Decide which bindings fit the transport and protect settlement keys | Deciding | Endpoint configuration |

#### Native callback contract

Every writer receives the **original Brighter message and the prepared wire value**, after producer propagation and declarative projection. It may return a replacement. Treat the original as read-only. On receive, a native-to-native callback runs before default decoding. A native-to-Message callback supplies that decoded message directly. Both run before declarative restoration. A native-to-native reader can change protocol fields while retaining the gateway's default decoder. SQS, MQTT and RocketMQ expose a native-to-Message reader so the application can decode a partner envelope directly. The SQL and Redis gateways pass the serialized string that their queues store. In each case the gateway takes settlement information from the original delivery.

Register callbacks at startup, make them safe for concurrent calls, and expect repeat calls during retries or batch preparation. Copy any SDK delivery buffer the callback needs to retain after it returns.

| Gateway | Write value and result | Read input → output | Source of settlement identity |
| --- | --- | --- | --- |
| Direct SQS and SNS, SDKs v3 and v4 | SendMessageRequest or PublishRequest | SQS Message → Brighter Message | ReceiptHandle and FIFO metadata from the received SQS message |
| Azure Service Bus | ServiceBusMessage | Editable ServiceBusMessage → ServiceBusMessage | Original lock token, sequence number and session |
| Kafka | Kafka record | Kafka record → Kafka record | Topic, partition and offset from ConsumeResult |
| Google Pub/Sub, pull and streaming | PubsubMessage | PubsubMessage → PubsubMessage | Original delivery acknowledgement ID |
| RabbitMQ, synchronous and asynchronous | RmqWireMessage | RmqWireMessage → RmqWireMessage | Original delivery channel, tag and physical routing information |
| MQTT | MqttApplicationMessage | MQTT packet → Brighter Message | Original broker topic and delivery |
| RocketMQ | SDK Message | MessageView → Brighter Message | Original SDK delivery view |
| SQL Server and PostgreSQL | Serialized string | String → string | Dequeued row and channel |
| Redis | Serialized string | String → string | Stored message key and in-flight queue entry |

#### Binding contract

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| Map | A field and destination | A new immutable set of bindings | Duplicate source or overlapping destination |
| Write | A Brighter message after trace propagation | A projected message and any native attributes | Unrepresentable target or incompatible JSON body |
| Read | A decoded message and partner metadata | A message with restored fields | Invalid value for a configured field |

#### Where each type is touched

| Assembly | Types | Change |
| --- | --- | --- |
| Core | Publication, Subscription | Optional WireMapping on either endpoint |
| Core | WireMessageMapping, WireField, WireTarget, WireMappingPlan | Immutable bindings, field conversions, destinations and gateway operations |
| Core | MessageHeader | Internal SetWireMessageId and SetWireTimeStamp restore decoded identity and time after initialization |
| Core | JsonWireMessage | Versioned single-payload representation and legacy decoding |
| Core | WireMappingException, OutboxProducerMediator | Distinguish unencodable messages during dispatch |
| RabbitMQ sync and async | RmqWireMessage | Native AMQP properties and body supplied to callbacks |
| Azure Service Bus | IAmAnAzureServiceBusRequeueSchedulerFactory | Bind a retry writer to one publication |
| SQL Server | MsSqlQueuePublication | Configure queue-specific publication and native writer |
| All participating gateways | Concrete publication and subscription callback properties | Expose native shapes in their own SDK assembly. Republish-capable subscriptions can supply retry writers. |

TextContextPropogator, BrighterTracer, the outbox schema and the IAmAMessageProducer contracts retain their existing responsibilities.

#### Failure and settlement decisions

| Situation | Direction | Outcome and settlement | Diagnostic or recovery |
| --- | --- | --- | --- |
| Reserved or overlapping keys, unsupported attribute, impossible AWS budget | Configuration | Reject endpoint assignment before dispatch | ConfigurationException identifies the name or required capacity |
| Body rule encounters a non-object or duplicate property names, unsupported bag value, completed AWS packet too large | Send | Throw WireMappingException before publish. The default outbox pipeline skips transient retries. Keep the original outstanding and continue other rows on the topic. | Log message ID, topic and reason. Correct producer data or deployment configuration, then sweep again. Verify confirmation before administratively retiring a row. |
| Malformed packet, failed native reader or invalid restored field | Receive | Return MT_UNACCEPTABLE with the original payload and settlement identity on mapped paths | Gateway logs the decode failure. The pump rejects according to the invalid-message policy. |
| Previously stored non-object envelope with newly configured body rules | Receive or retry | Read the legacy envelope, apply eligible bag rules and preserve its payload | No invalid-message event for an otherwise valid legacy delivery |
| Broker redelivery or retry by republishing | Retry | Use the original receipt for redelivery. For republish, use the subscription or retry publisher's writer and original physical destination where supported. | Configure external schedulers with the partner writer and physical destination |
| Unbound RabbitMQ invalid route | Reject | Leave source available for redelivery when the mandatory transfer fails | Restore the route, then allow the broker to redeliver |
| Transient broker error | Send | Normal transport resilience, outstanding row and topic circuit breaker apply | Inspect broker and confirmation telemetry |

A later publication-side invalid destination could transfer the original stored message with origin and error metadata in the default encoding. It would require a confirmed transfer before marking the row dispatched, following the receive-side precedent in [ADR 0047](./0047-message-rejection-routing-strategy.md). This proposal leaves operators in control of the outstanding row. A sweep advances past a full page only when all its rows fail encoding. The rows stay outstanding, so the page offset remains valid. A partial page or a page with any publish attempt that did not fail encoding ends the sweep. Later sweeps can log the same failure until the row is repaired.

#### Compatibility and rollout

Null rules and null callbacks preserve the default wire format, normal decoding and outbox schema. Release notes enumerate deliberate changes to retry and failure handling. Mapped single-payload writers remove local delivery headers. Unacceptable mapped deliveries retain the original body. A missing or JSON-null alias preserves the default. A numeric, Boolean or composite inbound alias supplies its JSON text to the target field's ordinary parser.

| Writer | Reader | Native-header transport | Single-payload transport |
| --- | --- | --- | --- |
| Default | Default | Existing contract | Existing envelope |
| Default | Mapped | Missing aliases retain defaults | Reads existing envelope, including pre-deployment text and binary bodies |
| Mapped | Default | Required fields survive, but moved optional metadata can be lost. A custom codec requires compatible readers. | Bag-only retains envelope shape. Deploy a compatible reader before a body-rule writer. |
| Mapped | Mapped | Match names, types and callback codecs | Match body paths and supported metadata version |

Azure Service Bus and Google Pub/Sub inject the dispatch span on individual sends and mapped bulk sends. Their default bulk paths carry the trace fields already present on the message.

Deploy readers that accept both formats, drain old readers, then enable writers. During rollback, disable writers first and drain packets written in the new format. A custom reader must explicitly accept the old codec if staged deployment is required.

#### Why a reserved $brighter property?

The partner reads its own application object at the root. The reserved property carries the remaining headers needed for Brighter redelivery without inventing a separate side channel.

| Property | Meaning |
| --- | --- |
| version | Integer 1 selects the schema below. Unknown versions produce an unacceptable mapped delivery. Deploy readers accepting both versions before emitting a future version. |
| header | Required Brighter header object after projection and removal of local delivery metadata |
| bodyContentType | Optional media type when it differs from the header |
| bodyEncoding | Optional ASCII override. The default is UTF8. |

A foreign object without this property uses delivery defaults and then the declared aliases. For foreign messages, map the partner event ID when available. A durable row or Redis key supplies a fallback identity. With no durable identity, the topic and payload digest correlate redeliveries. Two genuinely distinct identical packets on the same topic share this fallback. An application object already containing the reserved root property cannot be projected.

### Technology Choices

#### Why share a typed C# declaration?

A field name and a destination express a common interoperation contract in both directions. Typed bindings can be validated at configuration time and do not require a parser for a second language. Native callbacks cover cases that need an SDK property or custom payload codec.

### Implementation Approach

The intended commit order keeps structural refactors separate from changes to delivery behavior.

1. Establish the default wire fixtures. Introduce immutable core bindings, format validation and projections.
2. Add the internal MessageHeader restoration methods for identity and timestamp.
3. Extract shared AWS and RabbitMQ code and gateway validation operations under the default wire-format tests.
4. Integrate the native-header gateways. Add failing tests for the packet, callback ordering and settlement before changing each encoder or decoder.
5. Integrate the single-payload codec, legacy envelope detection and stable delivery identities.
6. Bind retry writers and Azure schedulers to the original delivery. Exercise settlement and outbox failure isolation against real transports.

## Consequences

### Positive

A partner can move a trace field without replacing its request mapper. The reader can be deployed ahead of the writer.

### Negative

The public surface includes native delegate properties across gateway publication and subscription types, and an Azure scheduler factory. Callback code couples the application to an SDK. Every declaratively mapped send allocates a private projection. Body rules parse the whole body into a JsonNode DOM and serialize changed JSON. Legacy reads probe the body for compatibility and reuse the parsed DOM during restoration. Legacy republish may parse the body again during projection. Unmapped encoding avoids projection and DOM work. MQTT also tracks the original delivery topic for immediate retries. On single-payload transports, a writer with a body rule reserves the top-level property `$brighter` for versioned delivery metadata.

### Risks and Mitigations

Required routing values also retain their canonical representation. Gateways reject aliases that could corrupt settlement state. Native limits still apply, including the ten attributes available for raw SNS-to-SQS delivery.

## Alternatives Considered

| Alternative | Trade-off |
| --- | --- |
| A Func replacing the default codec | Supports arbitrary packets but forces simple field aliases to reconstruct required protocol defaults. Keep callbacks optional. |
| External DSL such as Bloblang | General transformations require a parser, another language and runtime validation for transport-specific keys. |
| Object Scoping base class | Inheritance can reuse setup but does not express the partner's paired send and receive locations. |
| A dedicated gateway for each partner | Duplicates transport lifecycle, rejection, retry and confirmation code. |
| A role interface per mapping | A class and registration per alias adds ceremony. SDK-typed delegates cover custom codecs while bindings cover common aliases. |
| Request mapping or a transform | Runs before the dispatch span and cannot choose native broker attributes. |

## References

- [User-defined wire message mapping](https://github.com/BrighterCommand/Brighter/issues/4170)
- [Wire mapping usage and transport conventions](../guides/wire-message-mapping.md)

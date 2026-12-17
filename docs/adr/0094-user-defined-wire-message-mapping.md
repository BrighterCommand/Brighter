---
id: 0094-user-defined-wire-message-mapping
title: "User-defined wire message mapping"
status: Proposed
author:
  - "Irakli Gabisonia"
created: 2026-12-10
summary: "Publications and subscriptions can override how a gateway maps Brighter headers and bodies to another framework’s message format."
tags:
  - "message-mapping"
  - "transports"
  - "observability"
---

# 94. User-defined wire message mapping

Date: 2026-12-10

## Status

Proposed

## Context

Each Brighter gateway chooses how to represent a `Message` on its transport.
Another framework may expect the same `MessageHeader` values under different names, or inside the body alongside the application data.
If the two frameworks disagree, the receiving service can lose a trace, miss a reply address or reject the message.
Applications need to override those choices in either direction without replacing the gateway.

### Terms

- A *span* records one operation in a trace, such as publishing an order. `MessageHeader.TraceParent` carries the W3C `traceparent` value that connects the next operation to that span.
- The *wire format* describes how a gateway represents a Brighter `Message` outside the application. Kafka uses a record with a key, headers and a value.
- A *mapping rule* pairs a `WireField`, such as `WireField.TraceParent`, with a `WireTarget`, such as a Kafka header named `x-trace-id`.
- The *bag* is `MessageHeader.Bag`, a dictionary of extra headers such as a tenant name.
- An *envelope* carries metadata and application data in the same body. The SQL Server gateway normally writes one JSON object with `header` and `body` properties.

### Scope

**Parent requirement** — [#4170, User-defined wire message mapping](https://github.com/BrighterCommand/Brighter/issues/4170)

**In scope**

- Set `Publication.WireMapping` for sends and `Subscription.WireMapping` for receives. Either can work independently.
- Write header values as strings in broker attributes, bag entries or JSON properties.
- Supply `MapToWire` or `MapFromWire` for changes that require access to the broker’s message type.
- Keep the receipt, lock or offset that identifies the original delivery.

**Out of scope**

- The request mapper still translates an application request into a `Message` and determines the body’s schema.
- The outbox schema, trace propagation and [CloudEvents structured encoding](./0008-support-cloud-events.md) stay unchanged.
- [Issue #4876](https://github.com/BrighterCommand/Brighter/issues/4876) proposes a separate destination for outbox messages that a producer cannot encode. [ADR 0047](./0047-message-rejection-routing-strategy.md) covers rejection by a consumer.

### Example of sending an order over Kafka

| Stage | What Brighter knows | What Brighter does |
| --- | --- | --- |
| Store | The order and its destination | Stores the `Message` in the outbox. |
| Send | The producer span and the publication’s rules | Writes `MessageHeader.TraceParent` to `x-trace-id` on the Kafka record. |
| Receive | The record and the subscription’s rules | Reads `x-trace-id` into `MessageHeader.TraceParent` before the message pump starts the consumer span. |

In this Kafka example, Brighter normally writes `ce_traceparent`. The order service looks for `x-trace-id` instead.
The producer span starts after Brighter stores the order. The gateway can write the span’s trace information when it sends the order.

### The forces

- Two frameworks can use the same broker and still disagree about the names and locations of header values.
- Some brokers limit the number of headers or carry only a body. The receiving framework may also require its own envelope.
- The outbox can hold a message across deployments. A corrected rule must apply to the next dispatch of that message.

## Decision

**Let each messaging gateway apply the publication’s rules when it sends a message and the subscription’s rules when it receives one.**

A `WireMessageMapping` describes both directions. Each rule tells the gateway where to write a header value and where to find it on receipt.
For a different envelope or broker-specific change, the application can supply `MapToWire` or `MapFromWire`.

The sequence diagrams use Kafka to show when gateways apply these rules. Each gateway handles its own delivery acknowledgements.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant O as Outbox
    participant D as OutboxProducerMediator
    participant P as Kafka producer
    participant M as WireMessageMapping
    participant K as Kafka
    D->>O: Read an outstanding order
    O-->>D: Message
    D->>P: Send the order
    P->>P: Set TraceParent from the producer span
    P->>M: Write the configured fields
    alt The order can be encoded
        M-->>P: Message copy and x-trace-id
        P->>P: Build the record and apply MapToWire if set
        P->>K: Publish the record
        K-->>P: Confirm delivery
        P-->>D: Report success
        D->>O: Mark the order dispatched
    else A field cannot be encoded
        M-->>P: WireMappingException
        P-->>D: Report the encoding failure
        D->>D: Log message ID and topic, then continue
    end
```

#### Example of sharing a Kafka rule

Here `publication` is a `KafkaPublication` and `subscription` is a `KafkaSubscription`.

```csharp
var mapping = new WireMessageMapping()
    .Map(WireField.TraceParent, WireTarget.Attribute("x-trace-id"));

publication.WireMapping = mapping;
subscription.WireMapping = mapping;
```

`WireMessageMapping.Write` copies the `Message` and moves the trace parent from the copy into `x-trace-id`.
The Kafka producer therefore omits `ce_traceparent`. The original `Message.Header.TraceParent` keeps its value.
Required fields such as `MessageHeader.Topic` and `MessageHeader.PartitionKey` stay in their usual locations even when a rule copies them elsewhere.

```mermaid
sequenceDiagram
    participant K as Kafka
    participant C as Kafka consumer
    participant M as WireMessageMapping
    participant P as Message pump
    K->>C: Record with its topic, partition and offset
    C->>C: Apply MapFromWire if set and build a Message
    C->>M: Read the record headers
    M-->>C: Message with TraceParent from x-trace-id
    C->>C: Attach the original topic, partition and offset
    C-->>P: Message
    P->>P: Start the consumer span and call the handler
    P->>C: Acknowledge after success
    C->>K: Commit the offset for the original delivery
```

If an older producer sends only `ce_traceparent`, the consumer reads that value. A missing `x-trace-id` leaves it in place.
If both headers are present, `WireMessageMapping.Read` uses `x-trace-id`.

The consumer always takes `TopicPartitionOffset` from Kafka’s original `ConsumeResult`. Changing the record cannot change which offset Brighter commits.

#### Choose where a value goes

```mermaid
flowchart TD
    A{"Where does the rule put the value?"} -->|Attribute| B["Write a broker header or attribute"]
    A -->|Bag| C["Write an entry in MessageHeader.Bag"]
    A -->|Body| D{"Can the gateway carry headers separately?"}
    D -->|Yes| E["Write the JSON property and send headers separately"]
    D -->|No| F["Write the JSON property and keep other headers in $brighter"]
```

For example, Kafka writes both bag entries and attributes as record headers. The gateway rejects two rules that would write the same header.
The SQL Server gateway has no separate broker headers and rejects `WireTarget.Attribute`.

### Where the pieces live

Kafka and PostgreSQL illustrate the two ways a gateway uses the core types. PostgreSQL uses `JsonWireMessage` to carry headers and data together.

```mermaid
flowchart TB
    subgraph Kafka["Paramore.Brighter.MessagingGateway.Kafka"]
        K["KafkaMessagePublisher and KafkaMessageCreator"]
    end
    subgraph Postgres["Paramore.Brighter.MessagingGateway.Postgres"]
        P["PostgresPublication and PostgresMessageConsumer"]
    end
    subgraph Core["Paramore.Brighter"]
        J["JsonWireMessage"] --> M["WireMessageMapping"]
        E["Publication and Subscription"] --> M
        M --> F["WireField and WireTarget"]
        M --> V["WireMappingPlan"]
    end
    K --> M
    P --> J
```

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Identify a value | `WireField` | Read and set a header property or bag entry | Doing | `MessageHeader` |
| Identify a location | `WireTarget` | Name the broker attribute, bag entry or JSON path | Knowing | `WireField` |
| Apply rules | `WireMessageMapping` | Copy the message and move values on send or restore them on receipt | Doing | `WireField`, `WireTarget`, `Message` |
| Check gateway restrictions | `WireMappingPlan` | Find configured fields and check for conflicting or reserved names | Knowing, deciding | `WireMessageMapping`, gateway validators |
| Store headers with the body | `JsonWireMessage` | Write and read the header and body when the gateway carries a single value | Doing | `WireMessageMapping` |
| Adapt a broker message | `MapToWire` and `MapFromWire` functions | Give the application access to the gateway’s message type | Doing | Gateway producer and consumer |
| Handle dispatch failures | `OutboxProducerMediator` | Distinguish an encoding error from a broker failure | Deciding | `WireMappingException`, outbox, producer |

#### WireMessageMapping

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Map` | One `WireField` and one `WireTarget` | A new mapping that also contains the previous rules | A second rule for the same field or overlapping targets raises `ConfigurationException`. |
| `Write` | The original `Message` after trace propagation | A copy for the gateway and any broker attributes | An incompatible value or body raises `WireMappingException`. |
| `Read` | A `Message` and access to the received attributes | A copy with the configured header values | A property with an invalid format can fail conversion to the required type. |

A body rule such as `WireTarget.Body("metadata", "trace")` addresses the `trace` property inside `metadata`.
Each argument names one JSON property. The body must be a UTF-8 or ASCII JSON object with unique property names.
Brighter looks up each property by name, so its position in the object does not matter. Brighter makes no guarantee about property order.
For a receiver that depends on order, use `MapToWire` to write the final body and check that the transport preserves it.

#### When to use MapToWire and MapFromWire

A callback is a function supplied by the application. A rule can rename a header. A callback can change the Kafka record key.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `MapToWire` | Original `Message` and the broker message built using the publication’s rules | The broker message to send | Returning null or throwing an exception prevents the send. |
| `MapFromWire` | The incoming value for the gateway below | A value for the gateway to read, or a Brighter `Message` | An invalid result or a decoding error makes the delivery unacceptable. |

#### When do callbacks run?

On send, the gateway applies the publication rules before calling `MapToWire`. Treat the original `Message` as read-only.
On receipt, the gateway calls `MapFromWire` before applying the subscription rules. Either callback may return a replacement value.

The Kafka example shows where the application can change a record.

1. `KafkaMessagePublisher` builds the record with `x-trace-id`. It passes the original `Message` and the record to `KafkaPublication.MapToWire` if configured.
2. The application can change the record key in that function. The producer sends the returned record.
3. On receipt, `KafkaMessageCreator` passes a copy of the record to `KafkaSubscription.MapFromWire` if configured. It builds a Brighter `Message` from the returned record.
4. `WireMessageMapping.Read` reads `x-trace-id` from that record and sets `MessageHeader.TraceParent`.

#### Why do the functions take different types?

Each gateway exposes the type it can read or write. Kafka supplies a record with its key, headers and body. A SQL queue stores a string.
The RabbitMQ client takes AMQP properties and body bytes as separate arguments when publishing. Brighter pairs them in `RmqWireMessage` so one callback can return both.
On receipt, the RabbitMQ gateway keeps the channel and delivery tag separately. Wrapping a Kafka record or SQL string would add no information.

On SQS, MQTT and RocketMQ, `MapFromWire` returns a Brighter `Message` directly. The subscription rules still apply to that message.
For example, the SQS consumer keeps the original `ReceiptHandle` so Brighter can acknowledge the right delivery.

| Gateway | Second argument and return type of `MapToWire` | `MapFromWire` input → result | What the consumer keeps |
| --- | --- | --- | --- |
| SQS and SNS, AWS SDK v3 and v4 | `SendMessageRequest` or `PublishRequest` | `Amazon.SQS.Model.Message` → Brighter `Message` | SQS receipt handle and FIFO delivery information |
| Azure Service Bus | `ServiceBusMessage` | Editable `ServiceBusMessage` → `ServiceBusMessage` | Lock token, sequence number and session from the received message |
| Kafka | `Confluent.Kafka.Message<string, byte[]>` | Kafka record → Kafka record | Topic, partition and offset from `ConsumeResult` |
| Google Pub/Sub, pull and streaming | `PubsubMessage` | `PubsubMessage` → `PubsubMessage` | Acknowledgement ID |
| RabbitMQ, sync and async | `RmqWireMessage` | `RmqWireMessage` → `RmqWireMessage` | Channel, delivery tag and routing information |
| MQTT | `MqttApplicationMessage` | `MqttApplicationMessage` → Brighter `Message` | Original broker topic and delivery |
| RocketMQ | `Org.Apache.Rocketmq.Message` | `MessageView` → Brighter `Message` | Original `MessageView` |
| SQL Server and PostgreSQL | `string` | `string` → `string` | Queue and row identifier |
| Redis | `string` | `string` → `string` | Message key and queue entry |

Configure callbacks at startup. Concurrent sends can call the same function, and retries or batch preparation can call it again.
Copy any broker buffer the application needs after the callback returns.

#### Why a reserved `$brighter` property?

A service may require metadata in the body even when the broker supports headers. For example, a Kafka body rule can put `trace` beside `orderId`.
Kafka can still carry the remaining headers separately. Consider the same order in a SQL queue.
Brighter’s usual envelope puts the order inside `body`. The receiving service expects `orderId` and `trace` at the top level. Sending just the order would discard the message ID and other headers.

The SQL Server, PostgreSQL, Redis and MQTT 3.1.1 gateways store or send one value per message.
On these gateways, a `WireTarget.Body` rule tells `JsonWireMessage.Write` to put the application fields at the top level.
The reserved `$brighter` property keeps the remaining headers together. A bag rule alone leaves the usual envelope in place.

```csharp
var bodyMapping = new WireMessageMapping()
    .Map(WireField.TraceParent, WireTarget.Body("trace"));
```

For an order with body `{"orderId":42}`, the gateway sends the following JSON. The example shows only the message ID inside `header`.

```json
{
  "orderId": 42,
  "trace": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "$brighter": {
    "version": 1,
    "header": { "messageId": "order-42" }
  }
}
```

On receipt, `JsonWireMessage.Read` removes `$brighter` from `Message.Body`. Both `orderId` and `trace` remain in the JSON.
Brighter also copies `trace` into `MessageHeader.TraceParent`.

| Property inside `$brighter` | Meaning |
| --- | --- |
| `version` | Required format number. Readers understand version 1. Deploy readers that understand both versions before any producer sends version 2. |
| `header` | Required `MessageHeader` after the gateway removes information specific to the previous delivery. |
| `bodyContentType` | The media type of `MessageBody` when it differs from `MessageHeader.ContentType`. |
| `bodyEncoding` | `ASCII` when the body uses ASCII. The reader assumes UTF-8 when absent. |

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `JsonWireMessage.Validate` | A mapping for one of these four gateways | The validated mapping | A broker attribute or a path starting with `$brighter` raises `ConfigurationException`. |
| `JsonWireMessage.Write` | A `Message` and the publication’s rules | The usual envelope or the application JSON with `$brighter` | If a body rule would overwrite an existing top-level `$brighter` property, the producer throws `WireMappingException`. |
| `JsonWireMessage.Read` | The received string, topic, subscription rules and optional delivery ID | A `Message` with `$brighter` removed from the application body | A missing `header` or unsupported `version` inside `$brighter` raises `JsonException`. The gateway marks the delivery unacceptable. |

#### What if the receiver rejects extra JSON properties?

Some third-party consumers reject JSON that contains an unknown property such as `$brighter`.
For a strict receiver, use [`MapToWire` on its publication](../guides/wire-message-mapping.md#send-json-to-a-consumer-that-rejects-extra-properties) to remove `$brighter` after Brighter writes the mapped values.
The SQL Server example then sends just `orderId` and `trace`.

Removing `$brighter` loses every header stored only there. Map any required values, such as `WireField.MessageId`, to properties the receiver accepts.
Use the same callback when republishing to that receiver.

#### How the consumer identifies a message without `$brighter`

A subscription with a body rule recognises an older Brighter envelope and reads its existing header.
Another application might send only `{"orderId":42,"eventId":"placed-42"}`. Brighter treats that JSON as the body of an event.

`Message.Id` returns `MessageHeader.MessageId`. The first matching row determines its value for this event.

| Available information | Value of `Message.Id` |
| --- | --- |
| A rule maps `WireField.MessageId` to `WireTarget.Body("eventId")` and the sender supplied `eventId` | `placed-42` in this example. A second event for order 42 can have a different ID. |
| No mapped ID, but the gateway identifies the stored message | SQL Server uses `topic/rowId` (for example, `orders/21`), PostgreSQL uses `channel/rowId` and Redis uses `topic/messageKey`. |
| Neither source provides an ID | `JsonWireMessage` computes a SHA-256 hash of the topic length, topic name and body bytes. It encodes the result as Base64. |

When MQTT relies on the hash, two distinct events with identical bytes on the same topic share an ID.
Changing JSON property order can also change the bytes and therefore the ID. Map the sender’s unique event ID when the inbox needs it.

#### What happens when a message cannot be sent or read?

| Situation | What Brighter does | What to check |
| --- | --- | --- |
| Rules conflict with a gateway restriction | Rejects the configuration with `ConfigurationException`. | Check reserved names, overlapping paths and attribute limits. |
| A producer cannot encode a value | Throws `WireMappingException` before publication. The default outbox policy skips transient retries for this error. | Check the message ID, topic and logged reason. Repair the message or configuration. |
| The broker is temporarily unavailable | Leaves the row outstanding. The usual retry policy and topic circuit breaker apply. | Check the broker and publish confirmations. |
| A callback or rule fails while reading a delivery | The message pump rejects the original delivery as unacceptable. | Check the invalid message queue and the dead letter queue. |
| RabbitMQ cannot route a rejected message | Keeps the original delivery available if RabbitMQ cannot deliver the rejected message to the configured queue. | Restore the binding before redelivery. |

#### Why store the Brighter message in the outbox?

Brighter stores the original `Message` in the outbox before the producer applies any mapping rules.
On each dispatch attempt the gateway builds the broker message again using the current publication settings.
A corrected rule can therefore fix an outstanding message without anyone rewriting the row.
Storing only the broker message could discard the original header values needed to correct it.

#### What happens to the next outbox row?

Suppose two orders await dispatch to Kafka. The first contains plain text and the second contains a JSON object. The publication maps `WireField.TraceParent` to `WireTarget.Body("trace")`, which requires a JSON object.
`OutboxProducerMediator` logs the first order’s encoding failure and leaves that row outstanding. The failure does not trip the circuit breaker for the topic.
Brighter can still send the second order and mark it dispatched after confirmation.
If the receiver accepts a Kafka header instead, switching to `WireTarget.Attribute("x-trace-id")` lets the next sweep send the text order too.

- The sweeper reads the next page only if every row on a full page failed to encode. Those rows still occupy their original positions.
- If the page was short or any row could be encoded, the sweep stops after processing that page. A successful send can change the positions of outstanding rows.
- Each sweep starts at the first page. When a publication sets `Publication.MaxAge`, the sweeper excludes expired messages from every page.

#### How can an operator detect an encoding failure?

`OutboxProducerMediator` catches `WireMappingException` and logs an error with the topic and message ID, or the IDs in a failed batch.
Asynchronous dispatch also records the exception on the available tracing spans. Alert on the error log and group repeats by topic and message ID.

With [outbox notifications](./0093-outbox-failure-channel.md) enabled, a send that throws `WireMappingException` raises `OutboxNotificationKind.SendFailed`.
The publication’s channel receives the original exception for each affected message ID. The row stays outstanding.

If batch creation throws `WireMappingException`, Brighter tries to build a batch for each message separately.
It logs each message that still fails to encode. No send took place for that message, so it raises no `SendFailed` notification.

[Issue #4876](https://github.com/BrighterCommand/Brighter/issues/4876) covers forwarding the message to a separate queue after an encoding failure.

#### How does mapping affect retries and rejection?

Mapping adds no delivery order guarantee. For example, changing a Kafka record key can change which partition receives the message.

- On broker redelivery, the consumer applies its rules again. Brighter uses the broker’s receipt, lock or offset even if a callback replaces the message.
- When Brighter republishes, configure the retry publisher or subscription with the same rules and `MapToWire` callback. This preserves the receiving service’s format.
- If the gateway cannot read the delivery, it returns `MT_UNACCEPTABLE` with the original body and delivery details.
  `Reactor` and `Proactor` reject it with `RejectionReason.Unacceptable`, just as they do for a `MessageMappingException` from a request mapper.
  The gateway handles both failures the same way. For example, Kafka follows [ADR 0047](./0047-message-rejection-routing-strategy.md).
  It uses the configured invalid message queue or falls back to the dead letter queue when available.
  Azure Service Bus sends the delivery directly to its dead letter queue.

#### Compatibility and rollout

- Without rules or callbacks, gateways keep their usual format. The [release notes](../../release_notes.md) list changes to retries and error handling.
- If a configured property is absent or JSON `null`, the consumer keeps the value it already read from the message.
- For numbers, Booleans, arrays and objects, the consumer passes the JSON text to the field’s parser. A numeric `correlationId` of `42` becomes the text `"42"`.
- When an older envelope contains text or binary data, Brighter can still apply bag rules. A retry preserves that body and skips incompatible body rules.
- Azure Service Bus and Pub/Sub add the producer trace to individual sends. For bulk sends they do so when `WireMapping` or `MapToWire` is set. Otherwise, a batch carries the trace values already on each message.

| Producer | Consumer | Gateway with separate broker headers | SQL Server, PostgreSQL, Redis or MQTT |
| --- | --- | --- | --- |
| Default | Default | Usual headers and body | Usual envelope |
| Default | With rules | Missing fields leave existing header values intact | Consumer reads the existing envelope |
| With rules | Default | Consumer may miss a renamed optional header | Bag rules retain the envelope. A body rule changes the format. |
| With rules | With rules | Use matching header names and value types | Use matching JSON paths and a supported `$brighter` version |

Deploy consumers that accept both formats first. Retire older consumers before enabling the new producers.
To roll back, disable the new producers and drain messages in the new format before removing support from consumers.
A custom `MapFromWire` function must handle both formats during the transition.

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `Paramore.Brighter` | `Publication`, `Subscription` | Each exposes an optional `WireMapping`. |
| `Paramore.Brighter` | `WireMessageMapping`, `WireField`, `WireTarget`, `WireMappingPlan` | Define, validate and apply the rules. |
| `Paramore.Brighter` | `MessageHeader` | `SetWireMessageId` and `SetWireTimeStamp` let the reader restore the sender’s values. |
| `Paramore.Brighter` | `JsonWireMessage` | Reads and writes headers alongside the application JSON. |
| `Paramore.Brighter` | `OutboxProducerMediator`, `WireMappingException` | Keep an encoding error isolated to the affected message. |
| RabbitMQ sync and async | `RmqWireMessage` | Pairs the separate AMQP properties and body for the callback. |
| Azure Service Bus | `IAmAnAzureServiceBusRequeueSchedulerFactory` | `CreateRequeueScheduler` associates a scheduler with a publication. |
| SQL Server | `MsSqlQueuePublication` | Supplies the mapping and `MapToWire` for a SQL queue. |
| Gateway assemblies | Publication and subscription subclasses | Expose the callback types listed above. |

`BrighterTracer` and `TextContextPropogator` still propagate trace context. The request mapper, outbox schema and `IAmAMessageProducer` interfaces keep their existing contracts.

### Technology Choices

#### Why use a typed C# rule?

A single rule describes both directions. `Map` returns a new mapping, so publications and subscriptions can safely share the same rules.
The gateway can check the names against its restrictions when the application assigns `WireMapping`.

#### Why also offer callbacks?

A field rule cannot describe a proprietary body format. A callback can read those bytes while Brighter manages the broker connection and acknowledges delivery.
Gateway-specific callbacks keep broker libraries out of `Paramore.Brighter`. They also let a publication omit `$brighter` without adding a switch to `WireMessageMapping`.

### Implementation Approach

#### Record existing behaviour and share gateway code

1. Test the format each gateway sends without rules. For example, `DefaultKafkaWireFormatTests` checks the Kafka record and `DefaultSnsWireFormatTests` checks the SNS request.
2. Share the AWS code between SDK versions and the RabbitMQ code between synchronous and asynchronous gateways. Run the same format tests after each change.

#### Apply rules and test delivery

3. Add `WireField`, `WireTarget` and `WireMessageMapping`. In `WireMessageMappingTests`, use the same rules in both directions and check that the stored `Message` stays unchanged.
4. Use `MessageHeader.SetWireMessageId` and `MessageHeader.SetWireTimeStamp` to restore the sender’s values. Test that a missing field leaves the original header value intact.
5. Apply rules before `MapToWire` on send and after `MapFromWire` on receipt. For example, `KafkaValueOnlyMappingTests` checks that the consumer commits the original offset after a callback replaces the record.
6. Use `JsonWireMessage` for SQL Server, PostgreSQL, Redis and MQTT. Read an old envelope, a body with `$brighter` and a plain order. Check `Message.Id` on redelivery.
7. Test a retry through the configured publisher and the Service Bus scheduler. In `UnencodableOutboxMessageTests`, check that a bad order stays outstanding while its neighbour is sent.

## Consequences

### Positive

- A receiving service can continue a trace using its existing header name.
- A team can update consumers before producers. An outbox can keep messages written before the change.

### Negative

- Callbacks tie application code to broker types. For example, `KafkaPublication.MapToWire` and `KafkaSubscription.MapFromWire` both return a `Confluent.Kafka.Message<string, byte[]>`.
- Service Bus must select the right publication when scheduling a retry. `IAmAnAzureServiceBusRequeueSchedulerFactory.CreateRequeueScheduler` adds that responsibility to the public API.
- On each send with rules, `Message.CopyForDelivery` creates a new `Message` and `MessageHeader`. The copy initially shares the original body bytes.
- A body rule parses the whole JSON object. Changing a property requires Brighter to serialise the object again.
- Reading an older envelope can require parsing the body to check whether the rules apply. Republishing can repeat that work. Sending without rules avoids the mapping copy and this extra parsing.
- MQTT stores the original broker topic for each delivery so the consumer can retry on that topic.
- Applications using `JsonWireMessage` with body rules must reserve `$brighter`.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| A rule changes where the broker routes the message. | Keep required values such as the topic and partition key in their usual locations. Test delivery to the original destination. |
| A rule overwrites information used to acknowledge a delivery. | Reject reserved keys during configuration. Test rejection after a callback changes the input and throws. |
| SQS or raw SNS-to-SQS delivery exceeds ten attributes. | Validate the largest possible set of attributes at configuration time. Check the completed request again after `MapToWire`. |
| An operator overlooks a row that repeatedly fails to encode. | Use the logged message ID and topic to find and repair the outstanding row. |

## Alternatives Considered

| Alternative | Why the decision differs |
| --- | --- |
| Use callbacks alone | Renaming one field would require application code to read and write broker messages. |
| Use a separate language such as Bloblang | Applications would need another parser and would still need to check each broker’s reserved names. |
| Inherit from a common base class | Shared setup does not specify which field to read and write in both directions. |
| Keep the existing gateway or write one per service | The existing gateway fixes the header names. A replacement would duplicate retries and acknowledgement. |
| Register a class for each rule | A simple header rename would require a new type and a registration. |
| Use a request mapper or transform | The mapper can run before the producer span exists and cannot set Kafka record headers directly. |

## References

- [#4170, User-defined wire message mapping](https://github.com/BrighterCommand/Brighter/issues/4170)
- [Configuration examples and gateway conventions](../guides/wire-message-mapping.md)
- [ADR 0047, Message rejection routing](./0047-message-rejection-routing-strategy.md)
- [ADR 0089, Distributed outbox circuit breaker](./0089-distributed-outbox-circuit-breaker.md)

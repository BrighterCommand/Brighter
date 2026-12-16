---
id: 0094-user-defined-wire-message-mapping
title: "User-defined wire message mapping"
status: Proposed
author:
  - "Irakli Gabisonia"
created: 2026-12-10
summary: "A publication chooses where to send Brighter header values. A subscription reads them from broker headers, bag entries or JSON properties."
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

The Brighter Kafka producer normally writes trace information to `ce_traceparent`. An order service expects the same value in `x-trace-id`.
The order arrives, but the service cannot connect its work to the sender’s trace.
The request mapper cannot add the producer’s trace information if it stores the order before the producer starts work.

### Terms

- A *span* records one operation in a trace, such as publishing an order. `MessageHeader.TraceParent` carries the W3C `traceparent` value that connects the next operation to that span.
- The *wire format* describes how a gateway represents a Brighter `Message` outside the application. Kafka uses a record with a key, headers and a value.
- A *mapping rule* pairs a `WireField`, such as `WireField.TraceParent`, with a `WireTarget`, such as a Kafka header named `x-trace-id`.
- The *bag* is `MessageHeader.Bag`, a dictionary of extra headers such as a tenant name.
- An *envelope* stores the header and body together. For example, the SQL Server gateway normally writes one JSON object with `header` and `body` properties.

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

### Sending an order and continuing its trace

| Stage | What Brighter knows | What Brighter does |
| --- | --- | --- |
| Store | The order and its destination | Stores the `Message` in the outbox. |
| Send | The producer span and the publication’s rules | Writes `MessageHeader.TraceParent` to `x-trace-id` on the Kafka record. |
| Receive | The record and the subscription’s rules | Reads `x-trace-id` into `MessageHeader.TraceParent` before the message pump starts the consumer span. |

Dispatch is the first point where Brighter knows both the producer span and the header name. The stored order can stay unchanged.

### The forces

- Two subscribers may use different names for the same value.
- Kafka can carry headers alongside the body. A SQL queue stores the header and body together.
- Existing messages may still be waiting for dispatch or delivery when an application changes its configuration.

## Decision

**Let each messaging gateway apply the publication’s rules when it sends a message and the subscription’s rules when it receives one.**

A `WireMessageMapping` describes both directions. Applications can share it between a publication and a subscription. They can also supply functions to customise how a gateway builds or reads the broker message.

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

#### Use the same rule on send and receive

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

Kafka writes both bag entries and attributes as record headers. The gateway rejects two rules that would write the same header.
The SQL Server gateway has no separate broker headers and rejects `WireTarget.Attribute`.

### Where the pieces live

The arrows show which types the Kafka and PostgreSQL gateways use. The other gateways use the same core types.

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

#### When to use MapToWire and MapFromWire

A callback is a function supplied by the application. A rule can rename a header. A callback can change the Kafka record key.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `MapToWire` | Original `Message` and the broker message built using the publication’s rules | The broker message to send | Returning null or throwing an exception prevents the send. |
| `MapFromWire` | The incoming value for the gateway below | A value for the gateway to read, or a Brighter `Message` | An invalid result or a decoding error makes the delivery unacceptable. |

#### What runs first?

1. On send, `KafkaMessagePublisher` builds a record containing `x-trace-id`. It passes the original `Message` and that record to `KafkaPublication.MapToWire` if configured.
2. The function can change the record key or return a replacement record. Treat the original `Message` as read-only.
3. On receipt, `KafkaMessageCreator` calls `KafkaSubscription.MapFromWire` with a copy of the record if configured. It then builds a Brighter `Message` from the returned record.
4. `WireMessageMapping.Read` reads `x-trace-id` from that record and sets `MessageHeader.TraceParent`.

#### Why do the functions take different types?

Kafka and RabbitMQ can read the usual headers and body after the application edits a broker message. SQL Server, PostgreSQL and Redis instead read a string.
For SQS, MQTT and RocketMQ, `MapFromWire` can interpret the entire body and return a Brighter `Message` directly.

Subscription rules still apply to that `Message`. For example, SQS restores configured fields and attaches the original `ReceiptHandle` so Brighter can acknowledge the right delivery.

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

Consider the same order in a SQL queue. The receiving service expects `orderId` and `trace` at the top level of the JSON.
Brighter’s usual envelope puts the order inside `body`. Sending just the order would discard the message ID and other headers needed for redelivery.

The SQL Server, PostgreSQL, Redis and MQTT 3.1.1 gateways store or send one value per message.
On these gateways, a `WireTarget.Body` rule tells `JsonWireMessage.Write` to put the application fields at the top level.
The reserved `$brighter` property keeps the remaining headers together. A bag rule alone leaves the usual envelope in place.

```csharp
var bodyMapping = new WireMessageMapping()
    .Map(WireField.TraceParent, WireTarget.Body("trace"));
```

For an order with body `{"orderId":42}`, the gateway sends the following JSON. Only the message ID is shown inside `header`.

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

#### How the consumer identifies a message without `$brighter`

A subscription with a body rule recognises an older Brighter envelope and reads its existing header.
Another application might send only `{"orderId":42,"eventId":"placed-42"}`. Brighter treats that JSON as the body of an event.

`Message.Id` returns `MessageHeader.MessageId`. The first matching row determines its value for this event.

| Available information | Value of `Message.Id` |
| --- | --- |
| A rule maps `WireField.MessageId` to `WireTarget.Body("eventId")` and the sender supplied `eventId` | `placed-42` in this example. A second event for order 42 can have a different ID. |
| No mapped ID, but the gateway identifies the stored message | SQL Server uses `topic/rowId` (for example, `orders/21`), PostgreSQL uses `channel/rowId` and Redis uses `topic/messageKey`. |
| Neither source provides an ID | `JsonWireMessage` computes a SHA-256 hash of the topic length, topic name and body bytes. It encodes the result as Base64. |

This gives an MQTT delivery the same ID on retry. It also gives two distinct events the same ID if their topic and body bytes match.
Map the sender’s unique event ID if the inbox must distinguish them.

#### What happens when a message cannot be sent or read?

| Situation | What Brighter does | What to check |
| --- | --- | --- |
| Rules conflict with a gateway restriction | Rejects the configuration with `ConfigurationException`. | Check reserved names, overlapping paths and attribute limits. |
| A producer cannot encode a value | Throws `WireMappingException` before publication. The default outbox policy skips transient retries for this error. | Check the message ID, topic and logged reason. Repair the message or configuration. |
| The broker is temporarily unavailable | Leaves the row outstanding. The usual retry policy and topic circuit breaker apply. | Check the broker and publish confirmations. |
| A callback or rule fails while reading a delivery | Returns `MT_UNACCEPTABLE` with the original body and delivery details. The message pump rejects it. | Check the invalid-message route and [ADR 0047](./0047-message-rejection-routing-strategy.md). |
| RabbitMQ cannot route a rejected message | Keeps the original delivery available if RabbitMQ cannot deliver the rejected message to the configured queue. | Restore the binding before redelivery. |

#### What happens to the next outbox row?

Suppose the first order contains text and the second contains a JSON object. The publication maps `WireField.TraceParent` to `WireTarget.Body("trace")`, which requires a JSON object.
`OutboxProducerMediator` logs the first order’s encoding failure and leaves that row outstanding. The failure does not trip the circuit breaker for the topic.
Brighter can still send the second order and mark it dispatched after confirmation.

- The sweeper reads the next page only if every row on a full page failed to encode. Those rows still occupy their original positions.
- If the page was short or any row could be encoded, the sweep stops after processing that page. A successful send can change the positions of outstanding rows.
- The next sweep starts at the first page. The same error can recur until the operator repairs the row or the application changes its mapping.

#### Retries and acknowledgement

- Broker redelivery preserves the original message. When Brighter republishes a message, the retry publisher or subscription needs the same rules and `MapToWire` function.
- For an immediate Kafka retry, Brighter waits for confirmation before committing the original offset. The synchronous producer calls `Flush` and checks the delivery report.
- RabbitMQ targets the original queue. An immediate MQTT retry uses the original broker topic, including its prefix.
- Azure Service Bus uses the publication’s rules for a queue retry and can use the subscription’s rules when the publication has none. Each built-in scheduler uses its own publication.
- For an external scheduler, configure its publisher with the rules and the destination that received the original message.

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
| RabbitMQ sync and async | `RmqWireMessage` | Gives callbacks access to AMQP properties and body. |
| Azure Service Bus | `IAmAnAzureServiceBusRequeueSchedulerFactory` | `CreateRequeueScheduler` associates a scheduler with a publication. |
| SQL Server | `MsSqlQueuePublication` | Supplies the mapping and `MapToWire` for a SQL queue. |
| Gateway assemblies | Publication and subscription subclasses | Expose the callback types listed above. |

`BrighterTracer` and `TextContextPropogator` still propagate trace context. The request mapper, outbox schema and `IAmAMessageProducer` interfaces keep their existing contracts.

### Technology Choices

#### Why use a typed C# rule?

A single rule describes both directions. `Map` returns a new mapping, so publications and subscriptions can safely share the same rules.
The gateway can check the names against its restrictions when the application assigns `WireMapping`.

#### Why also offer callbacks?

A field name cannot describe how to decode a proprietary binary body. A callback can read those bytes without making the application manage a broker connection or acknowledge a delivery.
Keeping the functions on each gateway’s own types keeps broker libraries out of `Paramore.Brighter`.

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

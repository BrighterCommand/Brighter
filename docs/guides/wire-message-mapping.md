# User-defined wire message mapping

Set `WireMapping` on a publication or subscription when a partner uses a different convention for message metadata. Gateways without a configured mapping continue to use their existing wire format.

## Map a partner's fields

An order partner expects the W3C trace parent in a native attribute named `x-trace-id`, the trace state inside the JSON payload, and baggage in a custom bag entry. Declare those bindings once and share them between the writer and reader.

```csharp
var mapping = new WireMessageMapping()
    .Map(WireField.TraceParent, WireTarget.Attribute("x-trace-id"))
    .Map(WireField.TraceState, WireTarget.Body("metadata", "traceState"))
    .Map(WireField.Baggage, WireTarget.Bag("order-context"))
    .Map(WireField.ReplyTo, WireTarget.Bag("reply-address"));

var publication = new SqsPublication(new ChannelName(queueName))
{
    WireMapping = mapping
};

var subscription = new SqsSubscription<OrderPlaced>(
    channelName: new ChannelName(queueName),
    channelType: ChannelType.PointToPoint,
    messagePumpType: MessagePumpType.Proactor)
{
    WireMapping = mapping
};
```

Register the publication and subscription with the application as usual. Either can be configured independently. The producer applies the rules at dispatch, after trace propagation, to a copy of the Brighter message. The persisted outbox message retains its original headers and body. The consumer restores the fields before passing the message to the application. An inbound non-string JSON alias supplies its JSON text. If an alias is absent or null, the reader retains the field decoded by the gateway. This allows readers to be deployed ahead of writers.

Mappings are immutable. Each call to `Map` returns a new mapping. You can also map application metadata, for example `.Map(WireField.CorrelationId, WireTarget.Attribute("order-reference"))` or `.Map(WireField.Bag("tenant"), WireTarget.Body("customer", "tenantId"))`.

Bag strings retain their exact spelling while they remain strings. An outbox can deserialize a UUID or ISO 8601 timestamp as a typed value. When mapped, a `Guid` uses lowercase letters and hyphens, and a `DateTime` or `DateTimeOffset` uses the invariant round-trip format with seven fractional digits. The timestamp reflects the kind or offset available after deserialization.

| Destination | Wire representation |
| --- | --- |
| `WireTarget.Attribute("name")` | One native string attribute, header or user property. Supported by AWS, Azure Service Bus, Google Pub/Sub, Kafka, RabbitMQ and RocketMQ. |
| `WireTarget.Bag("name")` | A textual entry in the gateway's representation of the Brighter bag. AWS carries this bag in a JSON attribute. Some brokers flatten bag entries into application headers. |
| `WireTarget.Body("metadata", "trace")` | A string at `{"metadata":{"trace":"…"}}` in the application JSON object. Each argument is a literal property name. Requires a UTF-8 or ASCII JSON object with unique property names at each level. |

The rules relocate optional fields such as trace context, correlation ID, reply address and subject. For identity and routing fields, such as message ID, topic and partition key, the writer also keeps the canonical value the broker or the default encoder needs. The consumer keeps the application JSON, including mapped fields. Duplicate rules, overlapping JSON paths and reserved settlement keys are configuration errors. On gateways that flatten the bag into broker headers, a bag destination and an attribute destination must have distinct names. If you clear a mapped field before republishing, the writer removes its previous alias from the outgoing headers.

A mapped application bag entry preserves an empty string (`""`) in JSON, in another bag key, or in a native string attribute that accepts it. Removing the source key or setting it to null clears the alias on the next send. Optional Brighter headers still omit empty values. Both AWS SDK gateways reject an empty mapped SNS or SQS string attribute before sending and identify the source field and attribute name. Use a body or bag target if your AWS partner needs an empty string.

## Transport details

- Both AWS SDK packages support direct SQS and SNS-to-SQS with raw or wrapped delivery. SQS and raw SNS-to-SQS allow ten message attributes in total, including Brighter's defaults. The publication validates the worst-case count, including all optional canonical attributes. In the example, moving ReplyTo into the bag frees a slot for x-trace-id. A writer callback is checked against the limit after it returns. Bag and body fields can share existing wire containers. [Amazon SQS message metadata](https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html)
- SQL Server, PostgreSQL, Redis and MQTT 3.1.1 carry the message in a single payload. Use bag or body destinations on these gateways. With a body rule, the wire payload is the application JSON object and Brighter's other headers travel under a reserved top-level `$brighter` property. A consumer can also read a partner's plain object without that property. For example, map `WireField.MessageId` to the partner's event ID to retain its identity. A bag-only mapping retains the gateway's usual envelope. Previously stored native text or binary messages can still be consumed and retried with their original bodies.
- MQTT immediate retries publish to the exact broker topic that delivered the message, including the full prefix. The writer can encode a different logical topic in the payload. For a delayed MQTT retry, configure the external scheduler’s publisher with the physical destination and mapping.
- RabbitMQ native retries target the original queue. When decoding fails, rejecting an unacceptable delivery forwards the original bytes and rejection metadata to the invalid route. The gateway acknowledges the source after the broker confirms routing. If the route is unbound, the source remains available for redelivery.
- Kafka readers can return a record containing just a value. Body rules still run, missing header aliases use the decoder’s defaults, and acknowledgement uses the original partition and offset.
- Retry behavior follows the transport. Broker redelivery retains the packet. On gateways that republish, configure the same rules on the subscription or retry publisher. Azure Service Bus uses the publication's mapping when its native or built-in Azure scheduler publishes a queue retry. If the consumer factory has no publication mapping, it uses the subscription's rules. When an external scheduler republishes, configure its publisher with the rules and the physical queue or topic for the retry. This also applies when you map a logical topic to a partner field.

## Use a native callback

Use `MapToWire` or `MapFromWire` when a partner requires an arbitrary payload codec or native SDK property. Configure callbacks at startup and make them safe for concurrent sends and retries. A publication writer receives the Brighter message and the gateway's prepared wire value. Declarative rules have already been applied to the prepared value. On SQS, a subscription callback can decode a completely foreign payload directly into a Brighter message.

```csharp
subscription.MapFromWire = delivery => new Message(
    new MessageHeader(new Id(delivery.MessageId), new RoutingKey(queueName), MessageType.MT_EVENT),
    new MessageBody(delivery.Body));
```

When both settings are present, the SQS reader applies the subscription's rules to the callback result, then associates it with the original delivery receipt. If decoding fails, the consumer retains the original wire body and receipt for rejection.

| Gateway | Native callback values |
| --- | --- |
| AWS SDK v3 and v4 | Write SQS `SendMessageRequest` or SNS `PublishRequest`. Decode an AWS SQS `Message` to a Brighter `Message`. |
| Azure Service Bus | Edit a `ServiceBusMessage` on send or normalize an editable copy on receive. Settlement uses the original delivery. |
| Google Pub/Sub | Customize a `PubsubMessage`, including on pull and streaming subscriptions. |
| Kafka | Customize the record key, headers and value of a `Confluent.Kafka.Message<string, byte[]>`. |
| RabbitMQ sync and async | Customize the AMQP properties and body on `RmqWireMessage`. |
| MQTT | Write an `MqttApplicationMessage` or decode a received packet to a Brighter `Message`. |
| RocketMQ | Write an SDK `Message` or decode a `MessageView` to a Brighter `Message`. |
| SQL Server, PostgreSQL and Redis | Customize the serialized wire content on send, or normalize it for the gateway's decoder on receive. |


## Dispatch failures and bulk tracing

A WireMappingException leaves the stored message outstanding. The diagnostic identifies its ID, publication topic and encoding error. Correct the data or mapping and run the sweep again. If every message on a full page fails encoding, the sweeper checks the next page so later messages can still be sent. Each new sweep starts at the first page and retries outstanding rows. The default outbox pipeline applies transient backoff to broker errors.

Azure Service Bus and Google Pub/Sub preserve their existing unmapped bulk behavior. Single sends and mapped bulk sends inject the producer context. An unmapped bulk send carries the trace fields already on the message. Use a configured mapping if a partner needs the dispatch span on a bulk publish.

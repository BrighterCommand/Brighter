# User-defined wire message mapping

Set `Publication.WireMapping` to choose where Brighter sends header values. Set `Subscription.WireMapping` to read them back.
You can configure either one independently. Without rules or callbacks the gateway keeps its usual format.

## Share a rule between an SQS producer and consumer

An order service expects the W3C trace parent in an SQS message attribute called `x-trace-id`.
It reads the trace state from `metadata.traceState` in the JSON body.
This example also puts the baggage and reply address in `MessageHeader.Bag`, Brighter’s dictionary of extra headers.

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

Register the publication and subscription as usual. Each call to `Map` returns a new `WireMessageMapping`, so both can share the same rules.

1. The producer starts the trace span for the send and sets `MessageHeader.TraceParent`.
2. `WireMessageMapping.Write` copies the `Message` and collects the SQS attributes. The stored outbox message keeps its original headers and body.
3. The consumer reads the SQS message. `WireMessageMapping.Read` copies `x-trace-id` into `MessageHeader.TraceParent` before Brighter calls the handler.

## Choose where to put a header value

| Target | Where the gateway writes the value |
| --- | --- |
| `WireTarget.Attribute("name")` | A broker header, message attribute or application property. AWS, Azure Service Bus, Google Pub/Sub, Kafka, RabbitMQ and RocketMQ support this target. |
| `WireTarget.Bag("name")` | A string in `MessageHeader.Bag`. AWS stores the bag as one JSON attribute. Kafka writes each entry as a record header. |
| `WireTarget.Body("metadata", "trace")` | A string at `{"metadata":{"trace":"…"}}`. Each argument names one property. The body must be a UTF-8 or ASCII JSON object with unique property names. |

For example, `.Map(WireField.Bag("tenant"), WireTarget.Body("customer", "tenantId"))` copies the tenant name into `customer.tenantId`.
The consumer keeps that property in `Message.Body` when it reads the tenant name.

- Brighter moves optional fields such as the trace parent and reply address. It keeps required fields such as the topic, partition key and message ID in their usual locations too.
- Brighter rejects duplicate fields, overlapping JSON paths and keys the gateway needs to acknowledge a delivery.
- When a gateway writes bag entries as broker headers, each bag entry and broker attribute needs a distinct name.
- Clearing a mapped field before republishing removes its previous value from the outgoing headers.

### Missing values, empty strings and typed values

- A missing property or JSON `null` leaves the existing header value unchanged. This lets you deploy consumers before producers.
- For numbers, Booleans, arrays and objects, the consumer passes the JSON text to the field’s parser.
- Bag entries preserve empty strings in JSON and in broker attributes that accept them. Setting the entry to `null` or removing it clears the target on the next send.
- Optional Brighter headers omit empty values. Both AWS SDK versions reject an empty SQS or SNS string attribute before sending. Use a bag entry or JSON property instead.
- Strings in the bag keep their exact spelling. If the outbox reads a string as a `Guid`, Brighter writes it with lowercase letters and hyphens.
- Brighter writes `DateTime` and `DateTimeOffset` in the invariant round-trip format with seven fractional digits. The result reflects the kind or offset the outbox read.

## Transport details

### AWS

Both AWS SDK versions support direct SQS delivery and raw or wrapped SNS delivery to SQS.
[SQS message attributes](https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html) and raw SNS delivery to SQS have a limit of ten attributes, including Brighter’s own.

The publication checks the maximum count, including optional headers. Moving `ReplyTo` into the bag frees a slot for `x-trace-id` in the example.
The gateway checks the count again after `MapToWire` returns.

### SQL Server, PostgreSQL, Redis and MQTT 3.1.1

These gateways store the headers and body together. Use `WireTarget.Bag` or `WireTarget.Body`.

- A bag rule alone keeps the usual envelope, which stores the header and body together.
- A body rule puts the application properties at the top level of the JSON. Brighter stores the remaining headers under `$brighter` so it can recover them on receipt.
- Reserve `$brighter` for Brighter. Deploy consumers that understand this format before enabling body rules on producers.
- With a body rule, a consumer can also read plain JSON without `$brighter`. For `{"eventId":"placed-42"}`, map `WireField.MessageId` to `WireTarget.Body("eventId")` to use `placed-42` as `Message.Id`.
- Older messages can still contain text or binary bodies. Brighter preserves those bodies on retry and skips incompatible JSON rules.

[ADR 0094](../adr/0094-user-defined-wire-message-mapping.md) explains how Brighter chooses a message ID when the sender supplies none.

### Send JSON to a consumer that rejects extra properties

Suppose a SQL Server consumer accepts only `orderId` and `trace`. The order body is `{"orderId":42}`.
The publication rule adds `trace`. The gateway also writes `$brighter` so a Brighter consumer can recover the remaining headers.

Use `MsSqlQueuePublication.MapToWire` to remove `$brighter` for this consumer. The callback receives the JSON after the rule has run.
This example uses `System.Text.Json.Nodes` and `Paramore.Brighter.MessagingGateway.MsSql`.

```csharp
var orders = new MsSqlQueuePublication
{
    Topic = new RoutingKey("orders"),
    WireMapping = new WireMessageMapping()
        .Map(WireField.TraceParent, WireTarget.Body("trace")),
    MapToWire = (_, json) =>
    {
        var order = JsonNode.Parse(json)!.AsObject();
        order.Remove("$brighter");
        return order.ToJsonString();
    }
};
```

The callback leaves all application properties in place. Check that they match the consumer’s schema.
The consumer loses headers stored only in `$brighter`. If it needs the sender’s ID, agree on a property name and map `WireField.MessageId` too.
A Brighter subscriber reading this JSON needs a body rule. Without a mapped message ID, the SQL Server consumer uses the topic and row ID.

Rules match JSON properties by name, regardless of order. To specify an order, construct the final JSON in `MapToWire` and check that the transport preserves it.

### Retries and acknowledgement

When a broker redelivers the original message, it keeps the original format. When Brighter republishes, configure the same rules and callbacks on the subscription or retry publisher.

- MQTT retries immediately on the original broker topic, including its prefix. The topic inside the message can differ.
- RabbitMQ retries on the original queue. When the consumer rejects an unreadable message, it forwards the original bytes and rejection details to the configured queue.
  Brighter acknowledges the original delivery after RabbitMQ confirms routing. If the queue is unbound, the original message remains available for redelivery.
- Kafka accepts a record containing only a value from `MapFromWire`. Body rules still run. A missing header leaves the existing value unchanged. Brighter commits the original partition offset.
- Azure Service Bus uses the publication’s rules for a queue retry through a built-in scheduler. If the publication has no mapping, the consumer factory uses the subscription’s rules.
- With an external scheduler, configure its publisher with the same rules and the actual queue or topic for the retry. Include the MQTT prefix when applicable.

## Customize a broker message

Use `MapToWire` to change the broker message after Brighter applies the publication rules.
The function receives the original Brighter `Message` and the broker message to send. Treat the original as read-only.

Use `MapFromWire` to change how the consumer reads a delivery. For example, an SQS subscription can build a Brighter `Message` directly from the SQS body.
Configure both callbacks at startup if needed. Concurrent sends and retries can call the same function.

```csharp
subscription.MapFromWire = delivery => new Message(
    new MessageHeader(new Id(delivery.MessageId), new RoutingKey(queueName), MessageType.MT_EVENT),
    new MessageBody(delivery.Body));
```

Brighter applies the subscription rules to the returned `Message` and keeps the original SQS `ReceiptHandle` for acknowledgement.
If the callback fails, the consumer retains the original body and receipt so it can reject the delivery.

| Gateway | What the callbacks can change |
| --- | --- |
| AWS SDK v3 and v4 | Change an SQS `SendMessageRequest` or SNS `PublishRequest`. Convert an `Amazon.SQS.Model.Message` to a Brighter `Message`. |
| Azure Service Bus | Edit a `ServiceBusMessage` on send or a copy on receipt. Brighter keeps the original lock token. |
| Google Pub/Sub | Change a `PubsubMessage` on send or receipt, including pull and streaming subscriptions. |
| Kafka | Change the key, headers or value of a `Confluent.Kafka.Message<string, byte[]>`. |
| RabbitMQ sync and async | Change the AMQP properties or body of an `RmqWireMessage`. |
| MQTT | Change an `MqttApplicationMessage` on send or convert it to a Brighter `Message` on receipt. |
| RocketMQ | Change an `Org.Apache.Rocketmq.Message` on send or convert a `MessageView` to a Brighter `Message` on receipt. |
| SQL Server, PostgreSQL and Redis | Change the string the gateway writes to the queue or reads from it. |

## Dispatch failures and bulk tracing

If a producer throws `WireMappingException`, `OutboxProducerMediator` logs the exception, topic and affected message IDs at error level.
The affected rows stay outstanding. Other messages on the topic can still be sent.

- With `UseOutboxNotifications`, look for `OutboxNotificationKind.SendFailed` with a `WireMappingException` on the publication’s channel.
- Alert on the error log too. If Brighter cannot encode a message while preparing a batch, it logs that failure without raising `SendFailed`.
- If the rule is wrong, deploy a corrected publication. The next sweep applies the new rules to the original `Message` unless it has expired.
- If the stored body is invalid, repair the data. A later sweep can report the same error until the cause is fixed.

Each sweep starts at the first page. If every row on a full page fails to encode, the sweeper checks the next page.
Temporary broker failures still follow the usual retry policy.

Azure Service Bus and Google Pub/Sub add the producer’s trace information to each individual send.
For bulk sends they do so when `WireMapping` or `MapToWire` is set. Otherwise the batch carries the trace values already on each message.

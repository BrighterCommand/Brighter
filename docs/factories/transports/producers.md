# Producers

A producer sends a message via middleware. It may be a [point-to-point](https://www.enterpriseintegrationpatterns.com/patterns/messaging/PointToPointChannel.html) channel, in which case the producer writes directly to the channel, or it may be via a [broker](https://www.enterpriseintegrationpatterns.com/patterns/messaging/MessageBroker.html) in which case the message is sent to the broker, which routes it to the correct channel.

## Implementation

You MUST implement the `IAmAMessageProducer` interface and its derived sync interface `IAmAMessageProducerSync` and its derived async interface `IAmAMessageProducerAsync`. You SHOULD name the publisher `[XXXXX]MessageProducer` where `[XXXX]` is the name of the middleware or an abbreviation for it. For example we name the RabbitMQ publisher `RMQMessageProducer` and we name the Kafka publisher `KafkaMessageProducer`.

- `IAmAMessageProducer` has the following properties and methods:
  - `Publication` a property to store the publication (see [Publication](./publication.md)).
  - `Span` a property that enables us to set the `Activity` on an `IAmAMessageProducer`to participate in Open Telemetry.
  - `Scheduler` the scheduler that we will use for delayed publication (see [Scheduler](./scheduler.md)).
- `IAmAMessageProducerSync` and `IAmAMessageProducerAsync` derive from `IAmAMessageProducer` and are used to send messages to middleware. The separated interfaces allows clients to depend on either the sync or async operations. We use the `Async` suffix for async interfaces or methods.
  - `Send` and `SendAsync` are used to send a message to middleware.
  - `SendWithDelay` and `SendWithDelayAsync` are used to send a message to middleware with a delay. Either the middleware natively supports a delayed message send, or the consumer should use the scheduler to delay sending.

### Publisher

By convention, we use a "publisher" class to create the message. You SHOULD use a publisher to create the message to be sent over middleware. You SHOULD name the publisher `[XXXXX]MessagePublisher` where `[XXXX]` is the name of the middleware or an abbreviation for it. For example we name the RabbitMQ publisher `RMQMessagePublisher` and the Kafka publisher `KafkaMessagePublisher`.
  
The publisher has a `PublishMessage` or `PublishMessageAsync` method, which is implemented as follows, if the middleware supports headers:

```pseudo

  create the middleware message
  from the Brighter `Message`'s `Header` property, which is of type `MessageHeader`
    populate the middleware message with headers from the Brighter headers that match those from the CloudEvents standard
    populate the middleware's own 'standard' message headers with headers from the Brighter headers that match those
    from the Brighter header's user defined headers bag which is of type `Dictionary<string, object>` and contains user-defined values
      overwrite CloudEvents message headers from the Brighter bag entries which match "standard" or "cloud events" headers by name
      overwrite "standard" message headers from the Brighter bag entries which match "standard" or "cloud events" headers by name
      add the Brighter "bag" as a user defined message header with a JSON body for the dictionary elements
  populate the middleware message's body from the `Brighter` `Message`'s `Body' property. //REM: Depending on the format of the middleware's message you may need to access this as `Bytes()` or just as the `Value` property for a string.
  publish the message to the middleware

  ```

The publisher should have a static table of the header names for the middleware's 'standard' message format, we then check if a message header or bag property exists with the same name. This enables us to know where to write the Brighter header; over a middleware defined header, or as a user-defined header.

If the middleware does not support headers then we will need to use an envelope format instead, inlining the headers and body in the message. Use CloudEvents + JSON if the middleware does not come with its own headers + body format to use.

```pseudo

create the middleware message
from the Brighter `Message`'s `Header` property, which is of type `MessageHeader`
  serialize the headers that match the CloudEvents standard to JSON
  serialize the middleware's own 'standard' message headers from the
    from the Brighter header's user defined headers bag which is of type `Dictionary<string, object>` and contains user-defined values
      overwrite CloudEvents message headers from the Brighter bag entries which match "standard" or "cloud events" headers by name
      overwrite "standard" message headers from the Brighter bag entries which match "standard" or "cloud events" headers by name
      serialize the Brighter "bag" as a dictionary with a JSON body for the dictionary elements
  serialize the middleware message's body from the `Brighter` `Message`'s `Body' property. //REM: Depending on the format of the middleware's message you may need to access this as `Bytes()` or just as the `Value` property for a string.
  publish the message to the middleware
``` 

You SHOULD break these steps up into separate methods to reduce the cyclomatic complexity. You MAY add helper classes if warranted.

### Producer

The producer's implementation of the `Send` or `SendAsync` methods uses the publisher. We implement `SendWithDelay` or `SendWithDelayAsync` and then call those from `Send` and `SendAsync` with a `TimeSpan.Zero` to indicate no delay, for example:

```csharp
public void Send(Message message)
{
  SendWithDelay(message, TimeSpan.Zero);
}
```

We implement `SendWithDelayAsync` as follows:

```pseudo
ensure that we have a connection to the broker
create an instance of the publisher - passing any connection information needed to send the message
if the delay is `TimeSpan.Zero` 
  call the publisher's `PublishMessageAsync`
else
  use the `Scheduler` set on the producer to schedule the message with the delay.
  if we are on the async path
     if the scheduler supports `IAmAMessageSchedulerAsync` then
        schedule the message via `IAmAMessageSchedulerAsync`
        return
     elif the scheduler supports `IAmAMessageSchedulerSync` then
         schedule the message via `IAmAMessageSchedulerSync` then 
         return
     endif
  else
     if the scheduler supports `IAmAMessageSchedulerSync` then
        schedule the message via `IAmAMessageSchedulerSync`
        return
     elif the scheduler supports `IAmAMessageSchedulerAsync` then
         schedule the message via `IAmAMessageSchedulerAsync` then 
         return
     endif
  endif
  raise a `ConfigurationException` that there was no scheduler
endif

```

#### Marking Messages as Dispatched in the Outbox

When the message has been sent, we need to mark it as dispatched in the Outbox.

Some middleware will asynchronously confirm delivery of the message via a callback. For example, RabbitMQ has [Publisher Confirms](https://www.rabbitmq.com/docs/confirms) and Kafka. Other middleware, for example SQS, returns a value indicating whether we successfully published.

- If a `Producer` supports asynchronous confirmation that a message has been successfully persisted by the middleware the `Producer` MUST implement the interface `ISupportPublishConfirmation` and/or `ISupportPublishConfirmationAsync`.
- If a `Producer` DOEST NOT implement `ISupportPublishConfirmation` then
  - When the middleware returns a value the `OutboxProducerMediator` handles marking the message as dispatched in the `Outbox`. You MUST NOT handle this in the producer.
- else  
  - The `ISupportPublishConfirmation` interface contains an `event`, `OnMessagePublished` or `OnMessagePublishedAsync` which you MUST fire in response to the middleware invoking your callback that indicates to the `OutboxProducerMediator` that the message has been published successfully.
  - This allows `OutboxProducerMediator` to mark the message as dispatched in the `Outbox`. There is already code in `OutboxProducerMediator` to handle this and you MUST NOT write code there.

### Disposal

A producer often wraps a managed resource that connects to the middleware. `IAmAMessageProducerAsync` derives from `IAsyncDisposable` and `IAmAMessageProducerSync` derives from `IDisposable`. Both MUST implement clean up of resources and pending operations in disposal:

- Wait for any pending messages to be 'flushed' to the middleware. The middleware's client may be buffered and it is important to ensure that the buffer is flushed.
- Wait for any pending confirmations to have fired. This requires the producer to count the number of confirmations that it is awaiting.
- Establish a timeout for the completion of waits for flush and pending confirmations and exit after that timeout, even if all flushes or pending confirmations are not complete. This is to prevent disposal blocking for middleware outages. We accept the risk of sending a message multiple times (Guaranteed, AT LEAST ONCE delivery), and prefer that to never sending.
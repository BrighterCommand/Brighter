# RabbitMQ retries

RMQ.Sync and RMQ.Async support queue-targeted retries on stock RabbitMQ 3.13 and later with the `stream_queue` feature enabled. A retry of an invoice on Accounting returns to Accounting, even if Shipping subscribes to the same event. Native retries use the consuming connection, including its virtual host and TLS settings. Brighter removes RabbitMQ’s `CC` and `BCC` routing headers when publishing a retry so the broker routes it only to the selected queue.

## Selecting a scheduler

`RmqMessagingGatewayConnection.RequeueScheduler` defaults to `RequeueSchedulerMode.Native`. To override the connection default for one consumer factory, set its `Publication` to an `RmqPublication` with the desired `RequeueScheduler`. For a global scheduler, set the mode to `RequeueSchedulerMode.Global` and supply the scheduler to `RmqMessageConsumerFactory` or through the service activator. A reactor needs `IAmAMessageRequeueSchedulerSync`. A proactor needs `IAmAMessageRequeueSchedulerAsync`. The factory rejects a missing or incompatible global scheduler. The selected scheduler also handles immediate retries.

Native retries take a delay from zero through 65,535 seconds (18 hours, 12 minutes, 15 seconds). Zero uses RabbitMQ's default exchange to reach the named queue immediately. Positive delays round up to whole seconds. A negative delay or a duration above the maximum throws `ArgumentOutOfRangeException`. A busy or recovering broker can deliver later.

## Acknowledgement and recovery

Brighter publishes the retry as a persistent, mandatory message. The consumer acknowledges the original after RabbitMQ confirms routing. The connection’s `ContinuationTimeout` bounds the wait for that confirmation. For a delayed retry, the confirmation establishes that the first waiting queue accepted the copy. If the selected scheduler fails before returning and the RabbitMQ delivery channel is open, the message pump keeps the original unacknowledged and retries the transfer after its configured `DontAckDelay`. Repeated routing failures consume no additional quorum delivery attempts. Restoring the route resumes delivery automatically. Stopping the pump closes the consumer and releases the original for broker redelivery. A requeue configuration error stops the pump so operators can correct it before restarting. After the delivery channel closes, RabbitMQ requeues its unacknowledged deliveries. Brighter settles a delivery only on the channel that received it. If consumer acknowledgement fails after acceptance, RabbitMQ can redeliver the original alongside its retry. Handlers should tolerate duplicates.

Direct consumer callers can inspect `ChannelFailureException.RetryOnSameDelivery`. When it is true, retry `Requeue` on the same `Message` with backoff, or close the consumer to release the delivery. Calling `Nack` after every failed publish can exhaust the quorum queue’s delivery limit. Repeated consumer restarts or broker acknowledgement timeouts can also trigger redelivery. Configure a durable dead-letter route on the destination if those deliveries must survive exhaustion of its limit. [RabbitMQ quorum delivery limits](https://www.rabbitmq.com/docs/4.2/quorum-queues#poison-message-handling) · [RabbitMQ acknowledgement timeouts](https://www.rabbitmq.com/docs/4.2/consumers#acknowledgement-timeout)

To use the application's existing outbox, configure the consuming connection with the same outbox used by the dispatcher and register a dedicated RabbitMQ publication for replay on the consuming virtual host. Give the replay publication a distinct topic and the default empty CloudEvents type.

```csharp
var replayTopic = new RoutingKey("accounting.retry");
var replayPublication = new RmqPublication { Topic = replayTopic };
// Include replayPublication in the RmqMessageProducerFactory for this broker.
connection.UseRequeueOutbox(outbox, replayTopic);
```

RMQ.Sync takes an `IAmAnOutboxSync<Message, TTransaction>`. RMQ.Async takes an `IAmAnOutboxAsync<Message, TTransaction>` for either pump. Redeliveries reuse one outbox record for the replay topic, physical queue, event source and incoming delivery ID. Brighter uses the AMQP message ID first, then the CloudEvents ID if supplied. Both gateways accept the colon and underscore spellings of the CloudEvents source and ID. Two sources can use the same event ID on one queue and still receive independent retries. Once a retry reaches its queue, its new delivery ID identifies the next retry independently. If an external publisher supplies neither ID, an outbox-backed retry raises a configuration error before writing or acknowledging the delivery. Native retries without an outbox can still requeue anonymous deliveries.

Competing retries use the first stored record, including its queue, topology prefix, delay and handled count. Custom outboxes must preserve an existing row on a duplicate insert. Brighter stores the payload as Base64 so text and binary outboxes both preserve the original bytes. The RabbitMQ producer decodes it before publishing. Retries retain opaque and null AMQP headers, AMQP correlation ID, type, content type, content encoding, application ID, and priority. AMQP timestamps have whole-second precision. Brighter reads the fractional CloudEvents time when it falls within that second. It can also replay older, unencoded records with their existing IDs. Use updated replay producers before enabling this format on consumers, and drain outstanding encoded rows before rolling replay producers back. The outbox entry is marked dispatched after a confirmed, routed publish. Use the sweeper’s default single-message dispatch mode (`UseBulk = false`) for RabbitMQ publications. A sweeper can repeat an outstanding dispatch, with the stored delay starting at that publish. Durable outbox storage and broker acknowledgement are separate operations. Configure a persistent outbox and sweeper when outstanding retries must survive an application restart.

## Provisioning the native topology

`OnMissingChannel.Create` declares the following resources and bindings when the native consumer opens its channel. Applications on the same virtual host share the default prefix `brighter.requeue.v1`. Set `RequeueTopologyPrefix` on the connection to isolate deployments. Keep the old prefix available while it has waiting messages or outstanding outbox rows.

* Declare a durable topic exchange named `<prefix>.delivery`. Bind each physical destination queue to it with `#.<hash>`, where the hash is the uppercase hexadecimal SHA-256 digest of the UTF-8 queue name. Dots and wildcard characters in queue names are safe.
* For levels 0 through 15, declare a durable topic exchange and a durable quorum queue, both named `<prefix>.<level>`. The queue's arguments are `x-queue-type=quorum`, `x-message-ttl=1000 × 2^level` milliseconds, `x-dead-letter-strategy=at-least-once`, `x-overflow=reject-publish`, and `x-dead-letter-exchange` pointing to the next lower exchange. Level 0 forwards to the delivery exchange. Preserve the routing key during dead-lettering.
* At level N, bind the waiting queue with a pattern of `15 − N` leading `*.` words followed by `1.#`. Bind the next lower exchange with the same leading words followed by `0.#`. Positive delays publish at their highest set bit. A ten-second retry waits at levels 3 and 1 while shorter messages can take other routes.

`Validate` performs passive declarations of the exchanges and queues. Operators provision the bindings and check the queue arguments and effective broker policies using RabbitMQ management. Passive AMQP declarations establish existence only. `Assume` skips the declarations. Provision the same topology before starting consumers in either mode, including each destination binding. Reserve the prefix for the retry infrastructure. Use a durable classic or quorum destination for restart recovery. For a quorum destination, pass `isDurable: true` and select `QueueType.Quorum`. Also pass `isDurable: true` for classic RMQ.Sync destinations on RabbitMQ 4.3 and later. The broker rejects transient nonexclusive queues by default. [RabbitMQ queue durability](https://www.rabbitmq.com/docs/queues#durability)

The quorum waiting queue retains expired retries while their next route cannot accept them and periodically retries forwarding. Keep at-least-once dead-lettering and reject-publish effective at every stage. Account for the retained messages when sizing queues. [RabbitMQ quorum queue dead-lettering](https://www.rabbitmq.com/docs/quorum-queues#dead-lettering)

## Migrating delayed-message exchanges

Remove `Exchange.SupportDelay = true` or the `supportDelay: true` constructor argument. Both remain source-compatible and have no effect. Set the ordinary exchange type to its underlying type, such as `topic` or `fanout`. RabbitMQ rejects redeclaration of an existing exchange under a different type. Provision a replacement exchange and its bindings, then switch publishers and consumers after accounting for outstanding plugin-delayed messages. Existing plugin queues or exchanges are never deleted by Brighter.

Ordinary delayed publishing through `SendWithDelay` or `SendWithDelayAsync` now requires a compatible global message scheduler for a nonzero delay. Configure this even if all consumer retries use the native scheduler. A plain send still uses the ordinary exchange.

## Running the broker tests

```sh
docker compose -f docker-compose-rmq-native-delay.yaml up -d --wait
dotnet test --project tests/Paramore.Brighter.RMQ.Async.Tests --treenode-filter '/*/*/*/*[Category=RMQNativeDelay]'
dotnet test --project tests/Paramore.Brighter.RMQ.Sync.Tests --treenode-filter '/*/*/*/*[Category=RMQNativeDelay]'
```

The dedicated stock broker listens on localhost:5673. Set `RMQ_NATIVE_DELAY_URI` to run the transport tests against another broker. The restart tests interrupt the designated container. Run them separately on the dedicated fixture.

```sh
export RMQ_RESTART_TEST_CONTAINER=$(docker compose -f docker-compose-rmq-native-delay.yaml ps -q rabbitmq-native-delay)
dotnet test --project tests/Paramore.Brighter.RMQ.Async.Tests -f net10.0 --treenode-filter '/*/*/*/*[Category=RMQRestart]'
docker compose -f docker-compose-rmq-native-delay.yaml down -v
```

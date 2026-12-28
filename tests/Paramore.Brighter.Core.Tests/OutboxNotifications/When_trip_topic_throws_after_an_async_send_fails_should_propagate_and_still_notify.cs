using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Confirmation.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class TripTopicAfterAsyncSendNotificationTests
{
    [Test]
    public async Task When_trip_topic_throws_after_an_async_send_fails_should_propagate_and_still_notify()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var brokerFailure = new InvalidOperationException("broker unavailable");
        var producer = new ScriptedThrowingProducerAsync(orders, brokerFailure);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            outboxCircuitBreaker: new ThrowingOutboxCircuitBreaker(),
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await outbox.AddAsync(m1, context);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutboxAsync([m1.Id], context));
        notifications.Dispose();

        //Assert
        var breakerFailure = await Assert.That(exception).IsTypeOf<InvalidOperationException>();
        await Assert.That(breakerFailure.Message).IsEqualTo("Circuit breaker failure injected by the test");
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification).IsEqualTo(new OutboxNotification(m1.Id, orders, OutboxNotificationKind.SendFailed, brokerFailure, timeProvider.GetUtcNow()));
    }
}

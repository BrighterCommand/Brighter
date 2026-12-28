using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class OutstandingFetchFailureNotificationTests
{
    [Test]
    public async Task When_the_outstanding_fetch_throws_during_a_sweep_should_propagate_and_raise_nothing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new SequencedThrowingProducerAsync(orders) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var inner = new InMemoryOutbox(timeProvider);
        var readFailure = new InvalidOperationException("outbox unavailable");
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new FailingOutbox(inner) { OutstandingMessagesFailure = readFailure },
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        await inner.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context));
        notifications.Dispose();

        //Assert
        await Assert.That(exception).IsSameReferenceAs(readFailure);
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

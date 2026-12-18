using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class AsyncMarkDispatchedFailureNotificationTests
{
    [Fact]
    public async Task When_marking_dispatched_fails_after_an_async_send_should_notify_mark_dispatched_failed()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var failure = new InvalidOperationException("outbox unavailable");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new NonConfirmingProducerAsync(orders) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var store = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new FailingOutbox(store) { MarkDispatchedFailure = failure },
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        var message = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await mediator.AddToOutboxAsync(message, context);
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        //Act
        await mediator.ClearOutboxAsync([message.Id], context);
        notifications.Dispose();

        //Assert
        var notification = Assert.Single(await subscriber.ReceivedWhenClosedAsync());
        Assert.Equal(
            new OutboxNotification(
                new Id("m1"), orders, OutboxNotificationKind.MarkDispatchedFailed, failure, timeProvider.GetUtcNow()),
            notification);
        Assert.Equal(new Id("m1"), Assert.Single(await store.OutstandingMessagesAsync(TimeSpan.Zero, context)).Id);
    }
}

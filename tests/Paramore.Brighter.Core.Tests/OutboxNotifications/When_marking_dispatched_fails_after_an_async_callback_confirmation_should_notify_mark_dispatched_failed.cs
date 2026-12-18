using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class AsyncCallbackMarkDispatchedFailureNotificationTests
{
    public static TheoryData<Id> MessageIds => new() { new Id("m1"), Id.Empty };

    [Theory]
    [MemberData(nameof(MessageIds))]
    public async Task When_marking_dispatched_fails_after_an_async_callback_confirmation_should_notify_mark_dispatched_failed(
        Id id)
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var failure = new InvalidOperationException("outbox unavailable");
        var producer = new AsyncCallbackConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new FailingOutbox(new InMemoryOutbox(timeProvider)) { MarkDispatchedFailure = failure },
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        await producer.ConfirmAsync(new PublishConfirmationResult(true, id, orders, null));
        notifications.Dispose();

        //Assert
        var notification = Assert.Single(await subscriber.ReceivedWhenClosedAsync());
        Assert.Equal(
            new OutboxNotification(id, orders, OutboxNotificationKind.MarkDispatchedFailed, failure, timeProvider.GetUtcNow()),
            notification);
    }
}

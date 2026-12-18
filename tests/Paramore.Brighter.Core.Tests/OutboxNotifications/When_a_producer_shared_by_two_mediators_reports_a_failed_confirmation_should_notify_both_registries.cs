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

public class SharedProducerConfirmationNotificationTests
{
    [Fact]
    public async Task When_a_producer_shared_by_two_mediators_reports_a_failed_confirmation_should_notify_both_registries()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var sharedProducer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var firstProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, sharedProducer }
        });
        var secondProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, sharedProducer }
        });
        using var firstNotifications = new OutboxNotificationRegistry(firstProducerRegistry);
        using var secondNotifications = new OutboxNotificationRegistry(secondProducerRegistry);
        var firstSubscriber = new RecordingSubscriber(firstNotifications.LookupBy(orders));
        var secondSubscriber = new RecordingSubscriber(secondNotifications.LookupBy(orders));
        using var firstMediator = NewMediator(firstProducerRegistry, firstNotifications, timeProvider);
        using var secondMediator = NewMediator(secondProducerRegistry, secondNotifications, timeProvider);

        //Act
        sharedProducer.Confirm(new PublishConfirmationResult(false, new Id("m1"), orders, null));
        firstNotifications.Dispose();
        secondNotifications.Dispose();

        //Assert
        var first = Assert.Single(await firstSubscriber.ReceivedWhenClosedAsync());
        var second = Assert.Single(await secondSubscriber.ReceivedWhenClosedAsync());
        Assert.All([first, second], notification =>
        {
            Assert.Equal(new Id("m1"), notification.MessageId);
            Assert.Equal(OutboxNotificationKind.ConfirmationFailed, notification.Kind);
        });
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> NewMediator(
        ProducerRegistry producerRegistry, OutboxNotificationRegistry notifications, TimeProvider timeProvider)
        => new(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
}

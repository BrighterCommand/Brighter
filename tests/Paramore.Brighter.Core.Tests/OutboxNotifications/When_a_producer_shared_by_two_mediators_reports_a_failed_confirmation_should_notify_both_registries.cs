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

public class SharedProducerConfirmationNotificationTests
{
    [Test]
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
        var first = await Assert.That(await firstSubscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        var second = await Assert.That(await secondSubscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        foreach (var notification in new[] { first, second })
        {
            await Assert.That(notification.MessageId).IsEqualTo(new Id("m1"));
            await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.ConfirmationFailed);
        }
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> NewMediator(
        ProducerRegistry producerRegistry, OutboxNotificationRegistry notifications, TimeProvider timeProvider)
        => new(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
}

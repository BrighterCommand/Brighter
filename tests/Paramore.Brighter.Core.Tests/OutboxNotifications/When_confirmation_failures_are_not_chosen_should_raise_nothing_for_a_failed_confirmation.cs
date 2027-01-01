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

public class UnchosenConfirmationFailureNotificationTests
{
    [Test]
    public async Task When_confirmation_failures_are_not_chosen_should_raise_nothing_for_a_failed_confirmation()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(
            producerRegistry, new OutboxNotificationOptions { Kinds = OutboxNotificationKind.SendFailed });
        var channel = notifications.LookupBy(orders);
        var subscriber = new RecordingSubscriber(channel);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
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

        //Act
        producer.Confirm(new PublishConfirmationResult(false, new Id("m1"), orders, null));
        notifications.Dispose();

        //Assert
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(channel.DroppedCount).IsEqualTo(0);
    }
}

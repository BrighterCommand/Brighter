using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class SyncMissingPipelineNotificationTests
{
    [Test]
    public async Task When_a_sync_confirmation_finds_no_outbox_pipeline_should_notify_with_the_lookup_exception()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        var raised = TestExceptionRecorder.Capture(
            () => producer.Confirm(new PublishConfirmationResult(true, new Id("m1"), orders, null)));
        notifications.Dispose();

        //Assert
        await Assert.That(raised).IsNull();
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(notification.Topic).IsEqualTo(orders);
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.MarkDispatchedFailed);
        await Assert.That(notification.Exception).IsTypeOf<KeyNotFoundException>();
        await Assert.That(notification.OccurredAt).IsEqualTo(timeProvider.GetUtcNow());
    }
}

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

public class CallConfirmationFailureNotificationTests
{
    [Test]
    public async Task When_a_call_confirmation_fails_on_a_sync_confirming_producer_should_notify_confirmation_failed()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SucceedingSyncConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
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
        var call = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        mediator.CallViaExternalBus<Request, Reply>(call, new RequestContext());

        //Act
        producer.Confirm(new PublishConfirmationResult(false, new Id("m1"), orders, null));
        notifications.Dispose();

        //Assert
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.ConfirmationFailed);
    }
}

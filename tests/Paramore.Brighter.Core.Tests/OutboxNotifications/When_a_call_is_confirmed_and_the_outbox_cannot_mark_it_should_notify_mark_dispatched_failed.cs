using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ConfirmedCallMarkDispatchedFailureNotificationTests
{
    [Test]
    public async Task When_a_call_is_confirmed_and_the_outbox_cannot_mark_it_should_notify_mark_dispatched_failed()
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
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new FailingOutbox(new InMemoryOutbox(timeProvider)) { MarkDispatchedFailure = failure },
            timeProvider: timeProvider,
            notifications: notifications);
        var call = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        mediator.CallViaExternalBus<Request, Reply>(call, new RequestContext());

        //Act
        await producer.ConfirmAsync(new PublishConfirmationResult(true, new Id("m1"), orders, null));
        notifications.Dispose();

        //Assert
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.MarkDispatchedFailed);
        await Assert.That(notification.Exception).IsSameReferenceAs(failure);
    }
}

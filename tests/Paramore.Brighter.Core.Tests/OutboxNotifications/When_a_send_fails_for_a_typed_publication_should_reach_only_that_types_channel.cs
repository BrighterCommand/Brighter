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

public class TypedPublicationSendFailureRoutingTests
{
    [Test]
    public async Task When_a_send_fails_for_a_typed_publication_should_reach_only_that_types_channel()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var typeA = new CloudEventsType("order.a");
        var typeB = new CloudEventsType("order.b");
        var producerA = new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable"));
        producerA.Publication.Type = typeA;
        var producerB = new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable"));
        producerB.Publication.Type = typeB;
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(orders, typeB), producerB },
            { new ProducerKey(orders, typeA), producerA }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriberA = new RecordingSubscriber(notifications.LookupBy(orders, typeA));
        var subscriberB = new RecordingSubscriber(notifications.LookupBy(orders, typeB));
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
        var context = new RequestContext();
        var message = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, type: typeA, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await mediator.AddToOutboxAsync(message, context);

        //Act
        await mediator.ClearOutboxAsync([message.Id], context);
        notifications.Dispose();

        //Assert
        var notification = await Assert.That(await subscriberA.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
        await Assert.That(await subscriberB.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

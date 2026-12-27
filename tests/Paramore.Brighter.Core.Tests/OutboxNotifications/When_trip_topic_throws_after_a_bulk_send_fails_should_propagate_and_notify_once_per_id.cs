using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Confirmation.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class TripTopicAfterBulkSendNotificationTests
{
    [Test]
    public async Task When_trip_topic_throws_after_a_bulk_send_fails_should_propagate_and_notify_once_per_id()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var brokerFailure = new InvalidOperationException("broker unavailable");
        var producer = new NonConfirmingBulkProducerAsync(orders, brokerFailure);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            outboxCircuitBreaker: new ThrowingOutboxCircuitBreaker(),
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        foreach (var id in new[] { "m1", "m2" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, true, context));
        notifications.Dispose();

        //Assert
        var breakerFailure = await Assert.That(exception).IsTypeOf<InvalidOperationException>();
        await Assert.That(breakerFailure.Message).IsEqualTo("Circuit breaker failure injected by the test");
        var received = await subscriber.ReceivedWhenClosedAsync();
        await Assert.That(received.Select(n => n.MessageId.Value).Order()).IsEquivalentTo(["m1", "m2"], CollectionOrdering.Matching);
        foreach (var n in received)
        {
            await Assert.That(n.Topic).IsEqualTo(orders);
            await Assert.That(n.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
            await Assert.That(n.Exception).IsSameReferenceAs(brokerFailure);
        }
    }
}

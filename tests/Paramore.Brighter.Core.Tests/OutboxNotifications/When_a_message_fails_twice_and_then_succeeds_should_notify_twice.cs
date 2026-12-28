using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RepeatedSweepFailureNotificationTests
{
    [Test]
    public async Task When_a_message_fails_twice_and_then_succeeds_should_notify_twice()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SequencedThrowingProducerAsync(
            orders, new InvalidOperationException("first sweep"), new InvalidOperationException("second sweep"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var pipelinesWithoutRetry = new ResiliencePipelineRegistry<string>();
        pipelinesWithoutRetry.TryAddBuilder(CommandProcessor.OutboxProducer, (_, _) => { });
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            pipelinesWithoutRetry,
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);
        var sweepTimes = new List<DateTimeOffset>();

        //Act
        for (var sweep = 0; sweep < 3; sweep++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            sweepTimes.Add(timeProvider.GetUtcNow());
            await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context);
        }
        notifications.Dispose();

        //Assert
        var received = await subscriber.ReceivedWhenClosedAsync();
        await Assert.That(received.Select(n => n.MessageId.Value)).IsEquivalentTo(["m1", "m1"], CollectionOrdering.Matching);
        await Assert.That(received.Select(n => n.OccurredAt)).IsEquivalentTo(sweepTimes.Take(2), CollectionOrdering.Matching);
        await Assert.That(producer.SendCount).IsEqualTo(3);
    }
}

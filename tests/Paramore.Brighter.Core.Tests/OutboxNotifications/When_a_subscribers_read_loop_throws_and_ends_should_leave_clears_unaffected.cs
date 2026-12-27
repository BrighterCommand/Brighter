using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class FaultedSubscriberNotificationTests
{
    [Test]
    public async Task When_a_subscribers_read_loop_throws_and_ends_should_leave_clears_unaffected()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 2 });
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
        var ids = new[] { new Id("m1"), new Id("m2"), new Id("m3"), new Id("m4") };
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        var channel = notifications.LookupBy(orders);
        await mediator.ClearOutboxAsync([ids[0]], context);
        var subscriberFault = await TestExceptionRecorder.CaptureAsync(async () =>
        {
            await foreach (var _ in channel.ReadAllAsync())
                throw new InvalidOperationException("subscriber fault");
        }).WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That((await Assert.That(subscriberFault).IsTypeOf<InvalidOperationException>()).Message).IsEqualTo("subscriber fault");

        //Act
        var clearFaults = new List<Exception?>();
        foreach (var id in ids.Skip(1))
        {
            clearFaults.Add(await TestExceptionRecorder.CaptureAsync(() => mediator.ClearOutboxAsync([id], context)));
        }
        notifications.Dispose();

        //Assert
        foreach (var item in clearFaults)
        {
            await Assert.That(item).IsNull();
        }
        var received = new List<OutboxNotification>();
        await using var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Select(n => n.MessageId.Value)).IsEquivalentTo(["m3", "m4"], CollectionOrdering.Matching);
        await Assert.That(channel.DroppedCount).IsEqualTo(1);
    }
}

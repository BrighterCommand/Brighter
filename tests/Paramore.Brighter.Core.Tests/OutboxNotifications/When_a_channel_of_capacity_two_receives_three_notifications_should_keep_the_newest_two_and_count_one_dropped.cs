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

public class FullChannelNotificationTests
{
    [Test]
    public async Task When_a_channel_of_capacity_two_receives_three_notifications_should_keep_the_newest_two_and_count_one_dropped()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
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
        var ids = new[] { new Id("n1"), new Id("n2"), new Id("n3") };
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }

        //Act
        foreach (var id in ids)
        {
            await mediator.ClearOutboxAsync([id], context);
        }
        notifications.Dispose();

        //Assert
        var channel = notifications.LookupBy(orders);
        var received = new List<OutboxNotification>();
        await using var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Select(n => n.MessageId.Value)).IsEquivalentTo(["n2", "n3"], CollectionOrdering.Matching);
        await Assert.That(channel.DroppedCount).IsEqualTo(1);
    }
}

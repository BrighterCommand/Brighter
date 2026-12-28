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

public class NotificationOrderTests
{
    [Test]
    public async Task When_three_messages_fail_in_turn_should_deliver_them_in_that_order()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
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
        var ids = new[] { new Id("m1"), new Id("m2"), new Id("m3") };
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await mediator.ClearOutboxAsync(ids, context);
        notifications.Dispose();

        //Assert
        var received = new List<OutboxNotification>();
        await using var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Select(n => n.MessageId.Value)).IsEquivalentTo(["m1", "m2", "m3"], CollectionOrdering.Matching);
    }
}

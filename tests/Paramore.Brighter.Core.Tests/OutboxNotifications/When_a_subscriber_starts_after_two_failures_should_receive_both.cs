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

public class LateSubscriberNotificationTests
{
    [Test]
    public async Task When_a_subscriber_starts_after_two_failures_should_receive_both()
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
        var ids = new[] { new Id("m1"), new Id("m2") };
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        await mediator.ClearOutboxAsync(ids, context);

        //Act
        await using var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var firstRead = stream.MoveNextAsync().AsTask();
        notifications.Dispose();

        //Assert
        var received = new List<OutboxNotification>();
        var hasNext = await firstRead.WaitAsync(TimeSpan.FromSeconds(5));
        while (hasNext)
        {
            received.Add(stream.Current);
            hasNext = await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
        await Assert.That(received.Count).IsEqualTo(2);
        await Assert.That(received).Contains(notification => notification.MessageId == ids[0]);
        await Assert.That(received).Contains(notification => notification.MessageId == ids[1]);
    }
}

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

public class PerPublicationDropNotificationTests
{
    [Test]
    public async Task When_two_publications_fill_their_channels_should_count_drops_per_publication()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) },
            { invoices, new ScriptedThrowingProducerAsync(invoices, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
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
        var messages = new[]
        {
            NewMessage("m1", orders, timeProvider),
            NewMessage("m2", orders, timeProvider),
            NewMessage("m3", invoices, timeProvider)
        };
        foreach (var message in messages)
        {
            await mediator.AddToOutboxAsync(message, context);
        }

        //Act
        foreach (var message in messages)
        {
            await mediator.ClearOutboxAsync([message.Id], context);
        }
        notifications.Dispose();

        //Assert
        var ordersChannel = notifications.LookupBy(orders);
        var invoicesChannel = notifications.LookupBy(invoices);
        await Assert.That((await ReadToEndAsync(invoicesChannel)).Select(n => n.MessageId.Value)).IsEquivalentTo(["m3"], CollectionOrdering.Matching);
        await Assert.That(await ReadToEndAsync(ordersChannel)).HasSingleItem();
        await Assert.That(ordersChannel.DroppedCount).IsEqualTo(1);
        await Assert.That(invoicesChannel.DroppedCount).IsEqualTo(0);
    }

    private static Message NewMessage(string id, RoutingKey topic, TimeProvider timeProvider) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));

    private static async Task<List<OutboxNotification>> ReadToEndAsync(IAmAnOutboxNotificationChannel channel)
    {
        var received = new List<OutboxNotification>();
        await using var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        return received;
    }
}

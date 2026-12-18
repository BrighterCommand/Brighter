using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class MediatorDisposeNotificationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_mediator_is_disposed_with_buffered_notifications_should_deliver_them_and_end_the_stream(bool subscriberArrivesBeforeDispose)
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        var notifications = new OutboxNotificationRegistry(producerRegistry);
        var outbox = new InMemoryOutbox(timeProvider);
        var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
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
        await mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, false, context);

        var stream = subscriberArrivesBeforeDispose
            ? notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator()
            : null;

        //Act
        await Task.Run(mediator.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
        stream ??= notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var received = new List<OutboxNotification>();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }

        //Assert
        Assert.Equal(["m1", "m2"], received.Select(n => n.MessageId.Value).Order());
        Assert.All(received, n => Assert.Equal(OutboxNotificationKind.SendFailed, n.Kind));
    }
}

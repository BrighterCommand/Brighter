using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class CancelledReaderNotificationTests
{
    [Fact]
    public async Task When_a_reader_is_cancelled_after_its_first_read_of_a_full_buffer_should_throw_before_the_next_notification()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 2 });
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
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
        var channel = notifications.LookupBy(orders);
        using var cancellation = new CancellationTokenSource();
        var received = new List<OutboxNotification>();

        async Task ReadAndCancelAfterTheFirst()
        {
            await foreach (var notification in channel.ReadAllAsync(cancellation.Token))
            {
                received.Add(notification);
                await cancellation.CancelAsync();
            }
        }

        //Act
        var exception = await Record.ExceptionAsync(() => ReadAndCancelAfterTheFirst().WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        var cancelled = Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(cancellation.Token, cancelled.CancellationToken);
        var first = Assert.Single(received);
        await using var next = channel.ReadAllAsync().GetAsyncEnumerator();
        Assert.True(await next.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["m1", "m2"], new[] { first, next.Current }.Select(n => n.MessageId.Value).Order());
    }
}

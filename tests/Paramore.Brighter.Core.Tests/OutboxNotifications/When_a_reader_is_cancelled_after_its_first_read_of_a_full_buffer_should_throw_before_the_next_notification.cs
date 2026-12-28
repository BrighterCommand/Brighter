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
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class CancelledReaderNotificationTests
{
    [Test]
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
            DefaultResiliencePipelines.SkippingRetryDelays(),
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
        var exception = await TestExceptionRecorder.CaptureAsync(() => ReadAndCancelAfterTheFirst().WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        var cancelled = (OperationCanceledException)(await Assert.That(exception).IsAssignableTo<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(cancellation.Token);
        var first = await Assert.That(received).HasSingleItem();
        await using var next = channel.ReadAllAsync().GetAsyncEnumerator();
        await Assert.That(await next.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(new[] { first, next.Current }.Select(n => n.MessageId.Value).Order()).IsEquivalentTo(["m1", "m2"], CollectionOrdering.Matching);
    }
}

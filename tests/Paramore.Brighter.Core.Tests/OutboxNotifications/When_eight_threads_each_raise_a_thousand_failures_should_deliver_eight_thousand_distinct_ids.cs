using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ConcurrentRaisingNotificationTests
{
    [Test]
    public async Task When_eight_threads_each_raise_a_thousand_failures_should_deliver_eight_thousand_distinct_ids()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        var pipelinesWithoutRetry = new ResiliencePipelineRegistry<string>();
        pipelinesWithoutRetry.TryAddBuilder(CommandProcessor.OutboxProducer, (_, _) => { });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 8_000 });
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            pipelinesWithoutRetry,
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
        using var start = new ManualResetEventSlim();
        var writers = Enumerable.Range(0, 8)
            .Select(writer => new Thread(() =>
            {
                start.Wait();
                for (var i = 0; i < 1_000; i++)
                {
                    producer.Confirm(new PublishConfirmationResult(false, new Id($"w{writer}-m{i}"), orders, null));
                }
            })
            { IsBackground = true })
            .ToArray();
        foreach (var writer in writers)
        {
            writer.Start();
        }

        //Act
        start.Set();
        var allFinished = writers.All(writer => writer.Join(TimeSpan.FromSeconds(30)));
        notifications.Dispose();

        //Assert
        await Assert.That(allFinished).IsTrue();
        var channel = notifications.LookupBy(orders);
        var received = new List<OutboxNotification>();
        var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Select(notification => notification.MessageId).Distinct().Count()).IsEqualTo(8_000);
        await Assert.That(received.Count).IsEqualTo(8_000);
        await Assert.That(channel.DroppedCount).IsEqualTo(0);
    }
}

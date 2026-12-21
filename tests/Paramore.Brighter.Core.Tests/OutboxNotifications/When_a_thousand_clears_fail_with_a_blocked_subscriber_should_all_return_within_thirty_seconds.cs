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

public class BlockedSubscriberNotificationTests : IDisposable
{
    private readonly ManualResetEventSlim _releaseSubscriber = new();

    [Test]
    public async Task When_a_thousand_clears_fail_with_a_blocked_subscriber_should_all_return_within_thirty_seconds()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        var pipelinesWithoutRetry = new ResiliencePipelineRegistry<string>();
        pipelinesWithoutRetry.TryAddBuilder(CommandProcessor.OutboxProducer, (_, _) => { });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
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
        var context = new RequestContext();
        var ids = Enumerable.Range(1, 1000).Select(i => new Id($"m{i}")).ToArray();
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        var channel = notifications.LookupBy(orders);
        using var subscriberBlocked = new ManualResetEventSlim();
        _ = Task.Run(async () =>
        {
            await foreach (var _ in channel.ReadAllAsync())
            {
                subscriberBlocked.Set();
                _releaseSubscriber.Wait();
            }
        });

        //Act
        var clears = Task.Run(async () =>
        {
            await mediator.ClearOutboxAsync([ids[0]], context);
            subscriberBlocked.Wait(TimeSpan.FromSeconds(5));
            foreach (var id in ids.Skip(1))
            {
                await mediator.ClearOutboxAsync([id], context);
            }
        });
        var timeout = await TestExceptionRecorder.CaptureAsync(() => clears.WaitAsync(TimeSpan.FromSeconds(30)));

        //Assert
        await Assert.That(timeout).IsNull();
        await Assert.That(subscriberBlocked.IsSet).IsTrue();
        await Assert.That(channel.DroppedCount).IsBetween(998, 1000);
    }

    public void Dispose()
    {
        _releaseSubscriber.Set();
    }
}

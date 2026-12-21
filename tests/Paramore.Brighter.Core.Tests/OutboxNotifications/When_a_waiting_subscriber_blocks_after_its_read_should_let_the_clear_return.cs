using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class WaitingSubscriberClearTests : IDisposable
{
    private readonly ManualResetEventSlim _releaseSubscriber = new();

    [Test]
    public async Task When_a_waiting_subscriber_blocks_after_its_read_should_let_the_clear_return()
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
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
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
        var m1 = new Id("m1");
        await mediator.AddToOutboxAsync(
            new Message(
                new MessageHeader(m1, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);
        using var subscriberRead = new ManualResetEventSlim();
        var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var subscriber = BlockAfterTheFirstRead(stream, subscriberRead);

        //Act
        var clear = Task.Run(() => mediator.ClearOutboxAsync([m1], context));
        var timeout = await TestExceptionRecorder.CaptureAsync(() => clear.WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        await Assert.That(timeout).IsNull();
        await Assert.That(subscriberRead.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(subscriber.IsCompleted).IsFalse();
    }

    public void Dispose()
    {
        _releaseSubscriber.Set();
    }

    private async Task BlockAfterTheFirstRead(IAsyncEnumerator<OutboxNotification> stream, ManualResetEventSlim read)
    {
        if (await stream.MoveNextAsync().ConfigureAwait(false))
        {
            read.Set();
            _releaseSubscriber.Wait();
        }
    }
}

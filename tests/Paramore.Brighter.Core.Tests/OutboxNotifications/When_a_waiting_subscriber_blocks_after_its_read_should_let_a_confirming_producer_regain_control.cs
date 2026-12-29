using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class WaitingSubscriberConfirmationTests : IDisposable
{
    private readonly ManualResetEventSlim _releaseSubscriber = new();

    [Test]
    public async Task When_a_waiting_subscriber_blocks_after_its_read_should_let_a_confirming_producer_regain_control()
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
        using var subscriberRead = new ManualResetEventSlim();
        var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var subscriber = BlockAfterTheFirstRead(stream, subscriberRead);

        //Act
        var producerThread = new Thread(() => producer.Confirm(new PublishConfirmationResult(false, new Id("m1"), orders, null)))
        {
            IsBackground = true
        };
        producerThread.Start();
        var regainedControl = producerThread.Join(TimeSpan.FromSeconds(5));

        //Assert
        await Assert.That(regainedControl).IsTrue();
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

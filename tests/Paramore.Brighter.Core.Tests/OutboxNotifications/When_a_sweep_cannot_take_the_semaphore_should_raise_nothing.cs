using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class HeldSemaphoreSweepNotificationTests
{
    [Fact]
    public async Task When_a_sweep_cannot_take_the_semaphore_should_raise_nothing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new GatedProducerAsync(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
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
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await outbox.AddAsync(m1, context);
        var firstSweep = mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context);
        await producer.SendStarted.WaitAsync(TimeSpan.FromSeconds(5));

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context).WaitAsync(TimeSpan.FromSeconds(5));
        producer.Release();
        await firstSweep.WaitAsync(TimeSpan.FromSeconds(5));
        notifications.Dispose();

        //Assert
        Assert.Equal(1, producer.SendCount);
        Assert.Empty(await subscriber.ReceivedWhenClosedAsync());
    }
}

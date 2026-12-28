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

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class SweepAfterMaxAgeTests
{
    [Test]
    public async Task When_a_sweep_runs_after_a_messages_max_age_should_not_send_it_and_keep_counting_it_outstanding()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var maxAge = TimeSpan.FromMinutes(10);
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = maxAge }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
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
            new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await outbox.AddAsync(m1, context);

        //Act
        timeProvider.Advance(maxAge + TimeSpan.FromSeconds(1));
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);
        var sentAfterFirstSweep = bus.Stream(orders).Count();
        var undispatchedAfterFirstSweep = outbox.OutstandingMessages(TimeSpan.Zero, context).Select(m => m.Id.Value).ToList();

        timeProvider.Advance(TimeSpan.FromSeconds(5));
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);
        notifications.Dispose();

        //Assert
        await Assert.That(sentAfterFirstSweep).IsEqualTo(0);
        await Assert.That(undispatchedAfterFirstSweep).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
        await Assert.That(bus.Stream(orders)).IsEmpty();
        await Assert.That(outbox.GetOutstandingMessageCount(TimeSpan.Zero, context)).IsEqualTo(1);
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class ExpiredBacklogSweepPageTests
{
    [Test]
    public async Task When_an_expired_backlog_fills_a_sweep_page_should_still_send_the_unexpired_message()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 10, 1, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var maxAge = TimeSpan.FromMinutes(10);
        const int batchSize = 10;
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = maxAge }) }
        });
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
            timeProvider: timeProvider);
        var context = new RequestContext();

        var expiredStamp = new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero);
        var unexpiredStamp = new DateTimeOffset(2026, 12, 4, 12, 9, 0, TimeSpan.Zero);

        foreach (var expiredId in Enumerable.Range(1, 2 * batchSize).Select(i => $"expired-{i:00}"))
            await outbox.AddAsync(NewMessage(expiredId, orders, expiredStamp), context);
        await outbox.AddAsync(NewMessage("m1", orders, unexpiredStamp), context);

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(batchSize, TimeSpan.Zero, useBulk: false, context);

        //Assert
        await Assert.That(bus.Stream(orders).Select(message => message.Id.Value)).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
    }

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset timeStamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: timeStamp),
            new MessageBody("{}"));
}

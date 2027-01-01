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

public class MapperMovedTopicMaxAgeTests
{
    [Test]
    public async Task When_a_mapper_moves_a_message_to_a_topic_with_no_max_age_should_still_sweep_it()
    {
        //Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
        var ordersEu = new RoutingKey("orders.eu");
        var maxAge = TimeSpan.FromMinutes(10);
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
        var m3 = new Message(
            new MessageHeader(new Id("m3"), ordersEu, MessageType.MT_EVENT, timeStamp: start),
            new MessageBody("{}"));
        m3.Header.Bag[Message.ProducerTopicHeaderName] = orders.Value;
        await outbox.AddAsync(m3, context);

        timeProvider.SetUtcNow(start + maxAge + TimeSpan.FromSeconds(1));

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);

        //Assert
        await Assert.That(bus.Stream(ordersEu).Select(message => message.Id.Value)).IsEquivalentTo(["m3"], CollectionOrdering.Matching);
    }
}

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class TypedPublicationsMaxAgeTests
{
    [Test]
    public async Task When_typed_publications_on_a_topic_have_different_max_ages_should_apply_the_smallest_to_both()
    {
        //Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
        var typeA = new CloudEventsType("A");
        var typeB = new CloudEventsType("B");
        var maxAge = TimeSpan.FromMinutes(10);
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(orders, typeA), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = typeA, MaxAge = maxAge }) },
            { new ProducerKey(orders, typeB), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = typeB }) }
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
        await outbox.AddAsync(NewMessage("m1", orders, typeA, start), context);
        await outbox.AddAsync(NewMessage("m2", orders, typeB, start), context);

        timeProvider.SetUtcNow(start + maxAge + TimeSpan.FromSeconds(1));

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(10, TimeSpan.Zero, useBulk: false, context);

        //Assert
        await Assert.That(bus.Stream(orders)).IsEmpty();
    }

    private static Message NewMessage(string id, RoutingKey topic, CloudEventsType type, DateTimeOffset timeStamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, type: type, timeStamp: timeStamp),
            new MessageBody("{}"));
}

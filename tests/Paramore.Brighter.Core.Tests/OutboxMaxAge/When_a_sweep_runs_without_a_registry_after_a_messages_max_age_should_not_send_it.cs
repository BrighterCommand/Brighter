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

public class SweepWithoutRegistryAfterMaxAgeTests
{
    [Test]
    public async Task When_a_sweep_runs_without_a_registry_after_a_messages_max_age_should_not_send_it()
    {
        //Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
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
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: start),
                new MessageBody("{}")),
            context);

        timeProvider.Advance(maxAge + TimeSpan.FromSeconds(1));

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);

        //Assert
        await Assert.That(bus.Stream(orders)).IsEmpty();
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context).Select(message => message.Id.Value)).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
    }
}

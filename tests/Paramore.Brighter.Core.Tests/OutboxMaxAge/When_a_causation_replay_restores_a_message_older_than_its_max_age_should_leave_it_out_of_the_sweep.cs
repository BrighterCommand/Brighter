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

public class CausationReplayMaxAgeTests
{
    [Test]
    public async Task When_a_causation_replay_restores_a_message_older_than_its_max_age_should_leave_it_out_of_the_sweep()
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
        const string causationId = "causation-1";
        var context = new RequestContext();
        context.Bag[RequestContextBagNames.CausationId] = causationId;
        outbox.Add(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: start),
                new MessageBody("{}")),
            context);

        timeProvider.SetUtcNow(start + maxAge);
        outbox.MarkDispatched(new Id("m1"), context, timeProvider.GetUtcNow());
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        //Act
        outbox.ReplayCausation(causationId, context);
        var replayedStamp = outbox.Get(new Id("m1"), context).Header.TimeStamp;
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);

        //Assert
        await Assert.That(replayedStamp).IsEqualTo(start);
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context).Select(message => message.Id.Value)).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
        await Assert.That(bus.Stream(orders)).IsEmpty();
    }
}

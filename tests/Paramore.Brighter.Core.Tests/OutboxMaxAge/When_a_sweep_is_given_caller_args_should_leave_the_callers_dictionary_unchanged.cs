using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class SweepCallerArgsTests
{
    [Test]
    public async Task When_a_sweep_is_given_caller_args_should_leave_the_callers_dictionary_unchanged()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var maxAge = TimeSpan.FromMinutes(10);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = maxAge }) }
        });
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider);
        var callerArgs = new Dictionary<string, object> { ["tenant"] = "eu" };

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, new RequestContext(), callerArgs);

        //Assert
        await Assert.That(callerArgs).IsEquivalentTo(new Dictionary<string, object> { ["tenant"] = "eu" });
    }
}

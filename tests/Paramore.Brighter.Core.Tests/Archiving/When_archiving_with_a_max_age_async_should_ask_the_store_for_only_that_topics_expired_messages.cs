using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredQueryArgsAsyncTests
{
    [Test]
    public async Task When_archiving_with_a_max_age_async_should_ask_the_store_for_only_that_topics_expired_messages()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var audit = new RoutingKey("audit");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { audit, new InMemoryMessageProducer(bus, new Publication { Topic = audit, MaxAge = TimeSpan.FromMinutes(20) }) }
        });
        var outbox = new ArgsRecordingOutbox(new InMemoryOutbox(timeProvider));
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(30), new RequestContext());

        //Assert
        var ordersArgs = outbox.OutstandingArgs[1]!;
        await Assert.That(ordersArgs).ContainsKey("Topic");
        var topic = ordersArgs["Topic"];
        await Assert.That(topic).IsTypeOf<string>();
        await Assert.That(topic).IsEqualTo("orders");
        await Assert.That(ordersArgs).ContainsKey(OutboxMaxAges.OnlyExpiredArgsKey);
        var onlyExpired = await Assert.That(ordersArgs[OutboxMaxAges.OnlyExpiredArgsKey]).IsTypeOf<OutboxMaxAges>();
        await Assert.That(onlyExpired.ByTopic).IsEquivalentTo(new Dictionary<RoutingKey, TimeSpan> { { orders, TimeSpan.FromMinutes(10) } });
    }
}

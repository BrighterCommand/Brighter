using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredQueryCountTests
{
    [Test]
    public async Task When_a_run_moves_its_batch_or_asks_every_topic_should_ask_no_further_topic()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var billing = new RoutingKey("billing");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { payments, new InMemoryMessageProducer(bus, new Publication { Topic = payments, MaxAge = TimeSpan.FromMinutes(10) }) },
            { billing, new InMemoryMessageProducer(bus, new Publication { Topic = billing, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new CountingOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            new InMemoryArchiveProvider(),
            archiveBatchSize: 5,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();

        foreach (var (topic, count) in new[] { (orders, 10), (payments, 2), (billing, 1) })
        {
            for (var i = 1; i <= count; i++)
                await outbox.AddAsync(NewMessage($"{topic.Value}-{i}", topic, At(12, 0)), context);
        }

        async Task<int> ExpiredQueriesOfARun()
        {
            var queriesBefore = outbox.OutstandingMessagesAsyncCount;
            await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
            return outbox.OutstandingMessagesAsyncCount - queriesBefore;
        }

        //Act
        var firstRun = await ExpiredQueriesOfARun();
        var secondRun = await ExpiredQueriesOfARun();
        var thirdRun = await ExpiredQueriesOfARun();

        //Assert
        await Assert.That(firstRun).IsEqualTo(2);
        await Assert.That(secondRun).IsEqualTo(1);
        await Assert.That(thirdRun).IsEqualTo(3);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

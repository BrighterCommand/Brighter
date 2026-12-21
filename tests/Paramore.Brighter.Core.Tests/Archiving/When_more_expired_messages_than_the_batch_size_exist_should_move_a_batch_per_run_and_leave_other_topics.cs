using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredBatchTests
{
    [Test]
    public async Task When_more_expired_messages_than_the_batch_size_exist_should_move_a_batch_per_run_and_leave_other_topics()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var audit = new RoutingKey("audit");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { payments, new InMemoryMessageProducer(bus, new Publication { Topic = payments, MaxAge = TimeSpan.FromMinutes(10) }) },
            { audit, new InMemoryMessageProducer(bus, new Publication { Topic = audit }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            archiveBatchSize: 10,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();

        var expiredIds = new List<string>();
        for (var i = 1; i <= 4; i++)
        {
            await outbox.AddAsync(NewMessage($"o{i}", orders, At(12, 0)), context);
            expiredIds.Add($"o{i}");
        }
        for (var i = 1; i <= 15; i++)
        {
            await outbox.AddAsync(NewMessage($"p{i}", payments, At(12, 0)), context);
            expiredIds.Add($"p{i}");
        }
        for (var i = 1; i <= 3; i++)
        {
            await outbox.AddAsync(NewMessage($"d{i}", orders, At(11, 0)), context);
            await outbox.MarkDispatchedAsync(new Id($"d{i}"), context, dispatchedAt: At(12, 0));
        }
        for (var i = 1; i <= 25; i++)
        {
            await outbox.AddAsync(NewMessage($"old-a{i}", audit, At(11, 0)), context);
            await outbox.AddAsync(NewMessage($"new-a{i}", audit, At(12, 20)), context);
        }

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        var movedByFirstRun = archiveProvider.ArchivedMessages.Values.ToArray();
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That(movedByFirstRun.Count(message => message.Header.Bag.ContainsKey(Message.ExpiredAtHeaderName))).IsEqualTo(10);
        await Assert.That(movedByFirstRun.Length).IsEqualTo(13);
        await Assert.That(movedByFirstRun).DoesNotContain(message => message.Header.Topic == audit);
        await Assert.That(archiveProvider.ArchivedMessages.Keys.Order(StringComparer.Ordinal)).IsEquivalentTo(expiredIds.Concat(["d1", "d2", "d3"]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(outbox.EntryCount).IsEqualTo(50);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

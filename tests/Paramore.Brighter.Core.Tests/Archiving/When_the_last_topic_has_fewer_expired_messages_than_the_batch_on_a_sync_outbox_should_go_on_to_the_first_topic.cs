using System;
using System.Collections.Generic;
using System.Linq;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredWrapSyncTests
{
    [Test]
    public async Task When_the_last_topic_has_fewer_expired_messages_than_the_batch_on_a_sync_outbox_should_go_on_to_the_first_topic()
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
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new SyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            archiveBatchSize: 5,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();

        foreach (var (topic, count) in new[] { (orders, 10), (payments, 2), (billing, 10) })
        {
            for (var i = 1; i <= count; i++)
                outbox.Add(NewMessage($"{topic.Value}-{i}", topic, At(12, 0)), context);
        }

        RoutingKey[] TopicsMovedByARun()
        {
            var archivedBefore = archiveProvider.ArchivedMessages.Keys.ToHashSet();
            archiver.Archive(TimeSpan.FromMinutes(15), context);
            return archiveProvider.ArchivedMessages
                .Where(archived => !archivedBefore.Contains(archived.Key))
                .Select(archived => archived.Value.Header.Topic)
                .Distinct()
                .ToArray();
        }

        //Act
        var firstRun = TopicsMovedByARun();
        var secondRun = TopicsMovedByARun();
        var thirdRun = TopicsMovedByARun();
        var fourthRun = TopicsMovedByARun();

        //Assert
        await Assert.That(firstRun).IsEquivalentTo([billing], CollectionOrdering.Matching);
        await Assert.That(secondRun).IsEquivalentTo([orders], CollectionOrdering.Matching);
        await Assert.That(thirdRun).IsEquivalentTo([payments, billing], CollectionOrdering.Matching);
        await Assert.That(fourthRun).IsEquivalentTo([billing, orders], CollectionOrdering.Matching);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

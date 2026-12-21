using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverUnreadChannelTests
{
    [Test]
    public async Task When_a_subscriber_does_not_read_should_complete_the_archive_run_and_count_drops()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var id in new[] { "m1", "m2", "m3" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await Task.Run(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).WaitAsync(TimeSpan.FromSeconds(5));

        //Assert
        await Assert.That(outbox.EntryCount).IsEqualTo(0);
        await Assert.That(notifications.LookupBy(orders).DroppedCount).IsEqualTo(2);
    }
}

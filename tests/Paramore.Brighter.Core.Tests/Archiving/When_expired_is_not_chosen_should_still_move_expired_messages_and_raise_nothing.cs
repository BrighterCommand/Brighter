using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverWithExpiredNotNotifiedTests
{
    [Test]
    public async Task When_expired_is_not_chosen_should_still_move_expired_messages_and_raise_nothing()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(
            producerRegistry,
            new OutboxNotificationOptions { Kinds = OutboxNotificationKind.SendFailed, Capacity = 1 });
        var channel = notifications.LookupBy(orders);
        var subscriber = new RecordingSubscriber(channel);
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            archiveProvider,
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var id in new[] { "m1", "m2" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-15)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        await Assert.That(outbox.EntryCount).IsEqualTo(0);
        await Assert.That(archiveProvider.ArchivedMessages.Keys.Order(StringComparer.Ordinal)).IsEquivalentTo(["m1", "m2"], CollectionOrdering.Matching);
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(channel.DroppedCount).IsEqualTo(0);
    }
}

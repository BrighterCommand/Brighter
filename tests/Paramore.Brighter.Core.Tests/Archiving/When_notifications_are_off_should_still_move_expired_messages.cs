using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverWithNotificationsOffTests
{
    [Test]
    public async Task When_notifications_are_off_should_still_move_expired_messages()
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
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-15)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That(outbox.EntryCount).IsEqualTo(0);
        await Assert.That(archiveProvider.ArchivedMessages.Keys).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverMaxAgeTests
{
    [Test]
    public async Task When_archiving_with_a_max_age_should_move_expired_messages_marked_as_expired()
    {
        //Arrange
        var runAt = At(12, 30);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var audit = new RoutingKey("audit");
        var billing = new RoutingKey("billing");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { audit, new InMemoryMessageProducer(bus, new Publication { Topic = audit }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new SyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();

        outbox.Add(NewMessage("m1", orders, At(12, 0)), context);
        outbox.Add(NewMessage("m2", orders, At(12, 25)), context);
        outbox.Add(NewMessage("a1", audit, At(11, 0)), context);
        outbox.Add(NewMessage("b1", billing, At(11, 0)), context);
        outbox.Add(NewMessage("d1", orders, At(11, 0)), context);
        outbox.MarkDispatched(new Id("d1"), context, dispatchedAt: At(12, 0));

        //Act
        archiver.Archive(TimeSpan.FromMinutes(15), context);

        //Assert
        var archived = archiveProvider.ArchivedMessages;
        await Assert.That(archived.Keys.Order(StringComparer.Ordinal)).IsEquivalentTo(["d1", "m1"], CollectionOrdering.Matching);
        await Assert.That(await Assert.That(archived["m1"].Header.Bag[Message.ExpiredAtHeaderName]).IsTypeOf<string>()).IsEqualTo(runAt.ToString("O"));
        await Assert.That(archived["d1"].Header.Bag.ContainsKey(Message.ExpiredAtHeaderName)).IsFalse();
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context).Select(message => message.Id.Value).Order(StringComparer.Ordinal)).IsEquivalentTo(["a1", "b1", "m2"], CollectionOrdering.Matching);
        await Assert.That(outbox.EntryCount).IsEqualTo(3);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

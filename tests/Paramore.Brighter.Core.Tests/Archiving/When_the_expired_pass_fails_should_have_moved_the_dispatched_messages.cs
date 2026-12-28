using System;
using System.Collections.Generic;
using System.Linq;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverPassOrderTests
{
    [Test]
    public async Task When_the_expired_pass_fails_should_have_moved_the_dispatched_messages()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new ScriptedFailingArchiveProvider(new Id("e1"));
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new SyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        outbox.Add(NewMessage("m1", orders, At(11, 0)), context);
        outbox.MarkDispatched(new Id("m1"), context, dispatchedAt: At(11, 30));
        outbox.Add(NewMessage("e1", orders, At(10, 30)), context);

        //Act
        await Assert.That(() => archiver.Archive(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();

        //Assert
        await Assert.That(archiveProvider.Accepted.Select(message => message.Id.Value)).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context).Select(message => message.Id.Value)).IsEquivalentTo(["e1"], CollectionOrdering.Matching);
        await Assert.That(outbox.EntryCount).IsEqualTo(1);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

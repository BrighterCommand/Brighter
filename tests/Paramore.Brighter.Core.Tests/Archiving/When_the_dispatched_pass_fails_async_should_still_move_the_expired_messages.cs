using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverFailedDispatchedPassAsyncTests
{
    [Test]
    public async Task When_the_dispatched_pass_fails_async_should_still_move_the_expired_messages()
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
        var archiveProvider = new ScriptedFailingArchiveProvider(new Id("d1"));
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var id in new[] { "d1", "e1" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                    new MessageBody("{}")),
                context);
        }
        await outbox.MarkDispatchedAsync(new Id("d1"), context, runAt.AddMinutes(-25));

        //Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();

        //Assert
        await Assert.That(archiveProvider.Accepted.Select(message => message.Id)).IsEquivalentTo(new[] { new Id("e1") }, CollectionOrdering.Matching);
        await Assert.That(await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context)).IsEmpty();
        var dispatched = await outbox.DispatchedMessagesAsync(TimeSpan.Zero, context);
        await Assert.That(dispatched.Select(message => message.Id)).IsEquivalentTo(new[] { new Id("d1") }, CollectionOrdering.Matching);
    }
}

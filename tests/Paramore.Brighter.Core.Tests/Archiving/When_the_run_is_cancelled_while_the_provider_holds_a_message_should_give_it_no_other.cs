using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverCancelledRunTests
{
    [Test]
    public async Task When_the_run_is_cancelled_while_the_provider_holds_a_message_should_give_it_no_other()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { payments, new InMemoryMessageProducer(bus, new Publication { Topic = payments, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        using var run = new CancellationTokenSource();
        var archiveProvider = new CancellingArchiveProvider(run);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var (id, topic, age) in new[] { ("m1", orders, 30), ("m2", orders, 29), ("p1", payments, 30) })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-age)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context, run.Token)).Throws<OperationCanceledException>();

        //Assert
        await Assert.That(archiveProvider.Received).IsEquivalentTo(new[] { new Id("m1") }, CollectionOrdering.Matching);
    }
}

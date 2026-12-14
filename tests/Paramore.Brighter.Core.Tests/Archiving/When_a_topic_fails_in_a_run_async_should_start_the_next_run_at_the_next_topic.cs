using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverRotationAfterFailureAsyncTests
{
    [Fact]
    public async Task When_a_topic_fails_in_a_run_async_should_start_the_next_run_at_the_next_topic()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var billing = new RoutingKey("billing");
        var orders = new RoutingKey("orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { billing, new InMemoryMessageProducer(bus, new Publication { Topic = billing, MaxAge = TimeSpan.FromMinutes(10) }) },
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new ScriptedFailingArchiveProvider(new Id("b1"));
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            archiveBatchSize: 1,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(NewMessage("b1", billing, At(10, 30)), context);
        await outbox.AddAsync(NewMessage("o1", orders, At(10, 30)), context);
        await outbox.AddAsync(NewMessage("o2", orders, At(10, 31)), context);

        //Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context));
        var secondRun = await Record.ExceptionAsync(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context));

        //Assert
        Assert.Null(secondRun);
        Assert.Equal(["o1", "o2"], archiveProvider.Accepted.Select(message => message.Id.Value));
        Assert.Equal(["b1"], (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context)).Select(message => message.Id.Value));
        Assert.Equal(1, outbox.EntryCount);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}

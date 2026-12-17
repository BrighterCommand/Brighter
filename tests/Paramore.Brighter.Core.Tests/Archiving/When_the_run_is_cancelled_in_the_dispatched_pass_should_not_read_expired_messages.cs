using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverCancelledDispatchedPassTests
{
    [Fact]
    public async Task When_the_run_is_cancelled_in_the_dispatched_pass_should_not_read_expired_messages()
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
        var recordingOutbox = new ArgsRecordingOutbox(outbox);
        using var run = new CancellationTokenSource();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            recordingOutbox,
            new CancellingArchiveProvider(run),
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("d1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                new MessageBody("{}")),
            context);
        await outbox.MarkDispatchedAsync(new Id("d1"), context, runAt.AddMinutes(-25));

        //Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context, run.Token));

        //Assert
        Assert.Empty(recordingOutbox.OutstandingArgs);
    }
}

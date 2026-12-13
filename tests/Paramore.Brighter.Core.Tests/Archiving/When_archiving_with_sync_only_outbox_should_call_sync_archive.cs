using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.Hosting;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class TimedOutboxArchiverSyncFallbackTests
{
    [Fact]
    public async Task When_archiving_with_sync_only_outbox_should_call_sync_archive()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider();
        var innerOutbox = new InMemoryOutbox(timeProvider) { Tracer = new BrighterTracer() };
        var syncOnlyOutbox = new SyncOnlyOutboxWrapper(innerOutbox);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(syncOnlyOutbox, archiveProvider, loggerFactory: Initializer.TestLoggerFactory);
        var distributedLock = new SignallingLock();
        var options = new TimedOutboxArchiverOptions
        {
            TimerInterval = 5,
            MinimumAge = TimeSpan.FromMilliseconds(500)
        };
        var timedArchiver = new TimedOutboxArchiver<Message, CommittableTransaction>(archiver, distributedLock, options, logger: LoggerFactoryExtensions.CreateLogger<TimedOutboxArchiver<global::Paramore.Brighter.Message, global::System.Transactions.CommittableTransaction>>(Initializer.TestLoggerFactory));

        var context = new RequestContext();
        var routingKey = new RoutingKey("test-topic");
        var message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), routingKey, MessageType.MT_COMMAND),
            new MessageBody("test content")
        );
        innerOutbox.Add(message, context);
        innerOutbox.MarkDispatched(message.Id, context);

        timeProvider.Advance(TimeSpan.FromSeconds(30));

        //Act
        using var cts = new CancellationTokenSource();
        await timedArchiver.StartAsync(cts.Token);
        await distributedLock.WhenReleasedAsync();
        await timedArchiver.StopAsync(cts.Token);

        //Assert
        Assert.True(archiver.HasOutbox(), "Should have a sync outbox");
        Assert.False(archiver.HasAsyncOutbox(), "Should not have an async outbox");
        Assert.Equal(0, innerOutbox.EntryCount);
        Assert.Contains(
            new KeyValuePair<string, Message>(message.Id, message),
            archiveProvider.ArchivedMessages
        );
    }
}

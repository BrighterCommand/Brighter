using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Outbox.Hosting;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class TimedOutboxArchiverNoOutboxTests
{
    [Fact]
    public async Task When_archiving_with_no_outbox_configured_should_not_throw()
    {
        //Arrange — NullOutbox implements only IAmAnOutbox (neither sync nor async)
        var nullOutbox = new NullOutbox();
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(nullOutbox, archiveProvider, loggerFactory: Initializer.TestLoggerFactory);
        var distributedLock = new SignallingLock();
        var options = new TimedOutboxArchiverOptions
        {
            TimerInterval = 5,
            MinimumAge = TimeSpan.FromMilliseconds(500)
        };
        var timedArchiver = new TimedOutboxArchiver<Message, CommittableTransaction>(archiver, distributedLock, options, logger: LoggerFactoryExtensions.CreateLogger<TimedOutboxArchiver<global::Paramore.Brighter.Message, global::System.Transactions.CommittableTransaction>>(Initializer.TestLoggerFactory));

        //Act — should complete without throwing (FR3)
        using var cts = new CancellationTokenSource();
        await timedArchiver.StartAsync(cts.Token);
        await distributedLock.WhenReleasedAsync();
        await timedArchiver.StopAsync(cts.Token);

        //Assert
        Assert.False(archiver.HasAsyncOutbox(), "Should not have an async outbox");
        Assert.False(archiver.HasOutbox(), "Should not have a sync outbox");
        Assert.Empty(archiveProvider.ArchivedMessages);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class ArchiverRejectedMessageLoggingAsyncTests
{
    //the logger of a generic type is named without its type parameters
    private const string ArchiverCategory = "Paramore.Brighter.OutboxArchiver";
    private readonly CapturingLoggerProvider _logs;

    public ArchiverRejectedMessageLoggingAsyncTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_the_archive_provider_rejects_a_message_async_should_log_it()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ArchiverCategory);
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new ScriptedFailingArchiveProvider(new Id("m2")),
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var (id, age) in new[] { ("m1", 30), ("m2", 29) })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-age)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();

        //Assert
        var errors = _logs.Entries
            .Where(entry => entry.Category == ArchiverCategory && entry.LogLevel == LogLevel.Error)
            .Select(entry => entry.Message);
        await Assert.That(errors.Where(message => message.Contains("m2"))).HasSingleItem();
    }
}

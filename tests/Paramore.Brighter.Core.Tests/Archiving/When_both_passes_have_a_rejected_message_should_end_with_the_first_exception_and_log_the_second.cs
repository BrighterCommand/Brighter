using System;
using System.Collections.Generic;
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
public class ArchiverBothPassesRejectedTests
{
    //the logger of a generic type is named without its type parameters
    private const string ArchiverCategory = "Paramore.Brighter.OutboxArchiver";
    private readonly CapturingLoggerProvider _logs;

    public ArchiverBothPassesRejectedTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_both_passes_have_a_rejected_message_should_end_with_the_first_exception_and_log_the_second()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ArchiverCategory);
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var ofTheDispatched = new InvalidOperationException("dispatched message rejected");
        var ofTheExpired = new InvalidOperationException("expired message rejected");
        var archiveProvider = new RejectingArchiveProvider(new Dictionary<Id, Exception>
        {
            { new Id("d1"), ofTheDispatched },
            { new Id("e1"), ofTheExpired }
        });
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
        var thrown = await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();

        //Assert
        await Assert.That(thrown).IsSameReferenceAs(ofTheDispatched);
        await Assert.That(_logs.Entries).Contains(entry => entry.Category == ArchiverCategory
                     && entry.LogLevel == LogLevel.Error
                     && ReferenceEquals(entry.Exception, ofTheExpired));
    }
}

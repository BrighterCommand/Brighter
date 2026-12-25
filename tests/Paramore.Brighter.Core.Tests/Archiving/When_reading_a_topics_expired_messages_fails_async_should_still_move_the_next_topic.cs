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
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

[Collection(StaleMessageLoggingCollection.Name)]
public class ArchiverFailedTopicReadAsyncTests
{
    //the logger of a generic type is named without its type parameters
    private const string ArchiverCategory = "Paramore.Brighter.OutboxArchiver";
    private readonly CapturingLoggerProvider _logs;

    public ArchiverFailedTopicReadAsyncTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Fact]
    public async Task When_reading_a_topics_expired_messages_fails_async_should_still_move_the_next_topic()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ArchiverCategory);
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
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new FailingTopicReadOutbox(outbox, orders),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("p1"), payments, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                new MessageBody("{}")),
            context);

        //Act
        await Assert.ThrowsAsync<TimeoutException>(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context));

        //Assert
        Assert.Contains("p1", archiveProvider.ArchivedMessages.Keys);
        Assert.Empty(await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context));
        var errors = _logs.Entries
            .Where(entry => entry.Category == ArchiverCategory && entry.LogLevel == LogLevel.Error)
            .Select(entry => entry.Message);
        Assert.Single(errors, message => message.Contains("orders"));
    }
}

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
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class ArchiverUnattachedRegistryDropWarningTests
{
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public ArchiverUnattachedRegistryDropWarningTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_an_unattached_registry_drops_expired_notifications_should_still_warn()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ChannelCategory);
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var id in new[] { "m1", "m2" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        var warnings = _logs.Entries
            .Where(entry => entry.Category == ChannelCategory && entry.LogLevel == LogLevel.Warning)
            .Select(entry => entry.Message);
        await Assert.That(warnings).IsEquivalentTo(["Outbox notification channel for topic 'orders' and type '' is full; notifications dropped so far: 1"], CollectionOrdering.Matching);
    }
}

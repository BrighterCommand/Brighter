using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverFailedTopicDeleteAsyncTests
{
    [Test]
    public async Task When_deleting_a_topics_expired_messages_fails_async_should_still_move_the_next_topic()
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
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        var failingOutbox = new FailingDeleteOutbox(outbox, new Id("o1"));
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            failingOutbox,
            archiveProvider,
            archiveBatchSize: 3,
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var (id, topic, age) in new[] { ("o1", orders, 30), ("o2", orders, 29), ("p1", payments, 28), ("p2", payments, 27) })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-age)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();
        var leftByTheFirstRun = (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context))
            .Select(message => message.Id)
            .ToArray();
        failingOutbox.StopFailing();
        //the archive provider of this test keeps a message once, so start it again before the second run
        archiveProvider.ArchivedMessages.Clear();
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        await Assert.That(leftByTheFirstRun).IsEquivalentTo(new[] { new Id("o1"), new Id("o2"), new Id("p2") }, CollectionOrdering.Matching);
        var expiredForTheFailedDelete = (await subscriber.ReceivedWhenClosedAsync())
            .Count(notification => notification.Kind == OutboxNotificationKind.Expired && notification.MessageId == new Id("o1"));
        await Assert.That(expiredForTheFailedDelete).IsEqualTo(2);
    }
}

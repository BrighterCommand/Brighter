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

public class ArchiverRejectedMessageNotificationAsyncTests
{
    [Test]
    public async Task When_the_archive_provider_rejects_a_message_async_should_raise_expired_once_for_each()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new ScriptedFailingArchiveProvider(new Id("m2"));
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        foreach (var (id, age) in new[] { ("m1", 30), ("m2", 29), ("m3", 28) })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-age)),
                    new MessageBody("{}")),
                context);
        }

        //Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context)).ThrowsExactly<InvalidOperationException>();
        var leftByTheFirstRun = (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context))
            .Select(message => message.Id)
            .ToArray();
        archiveProvider.StopFailing();
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        await Assert.That(leftByTheFirstRun).IsEquivalentTo(new[] { new Id("m2") }, CollectionOrdering.Matching);
        var expiredIds = (await subscriber.ReceivedWhenClosedAsync())
            .Where(notification => notification.Kind == OutboxNotificationKind.Expired)
            .Select(notification => notification.MessageId)
            .ToArray();
        await Assert.That(expiredIds.Count(id => id == new Id("m1"))).IsEqualTo(1);
        await Assert.That(expiredIds.Count(id => id == new Id("m2"))).IsEqualTo(1);
        await Assert.That(expiredIds.Count(id => id == new Id("m3"))).IsEqualTo(1);
        await Assert.That(await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context)).IsEmpty();
        await Assert.That(archiveProvider.Accepted.Select(message => message.Id).OrderBy(id => id.Value)).IsEquivalentTo(new[] { new Id("m1"), new Id("m2"), new Id("m3") }, CollectionOrdering.Matching);
    }
}

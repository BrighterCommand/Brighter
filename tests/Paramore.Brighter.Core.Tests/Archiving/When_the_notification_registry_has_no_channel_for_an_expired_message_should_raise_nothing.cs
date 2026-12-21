using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverNoChannelNotificationTests
{
    [Test]
    public async Task When_the_notification_registry_has_no_channel_for_an_expired_message_should_raise_nothing()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var bus = new InternalBus();
        var notificationsProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { payments, new InMemoryMessageProducer(bus, new Publication { Topic = payments }) }
        });
        var archiverProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(notificationsProducerRegistry);
        var subscribers = notifications.Keys
            .Select(key => new RecordingSubscriber(notifications.LookupBy(key.RoutingKey, key.Type)))
            .ToList();
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: archiverProducerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                new MessageBody("{}")),
            context);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context));
        notifications.Dispose();

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(archiveProvider.ArchivedMessages.ContainsKey("m1")).IsTrue();
        foreach (var subscriber in subscribers)
        {
            await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
        }
    }
}

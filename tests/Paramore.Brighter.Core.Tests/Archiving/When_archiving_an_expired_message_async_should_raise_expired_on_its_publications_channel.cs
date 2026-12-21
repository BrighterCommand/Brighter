using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredNotificationAsyncTests
{
    [Test]
    public async Task When_archiving_an_expired_message_async_should_raise_expired_on_its_publications_channel()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var audit = new RoutingKey("audit");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) },
            { audit, new InMemoryMessageProducer(bus, new Publication { Topic = audit }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var ordersSubscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var auditSubscriber = new RecordingSubscriber(notifications.LookupBy(audit));
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-30)),
                new MessageBody("{}")),
            context);
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("d1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-90)),
                new MessageBody("{}")),
            context);
        await outbox.MarkDispatchedAsync(new Id("d1"), context, dispatchedAt: runAt.AddMinutes(-30));

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m1"), orders, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await auditSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

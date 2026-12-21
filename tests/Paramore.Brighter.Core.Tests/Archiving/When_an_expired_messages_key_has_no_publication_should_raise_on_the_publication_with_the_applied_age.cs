using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredFallbackNotificationTests
{
    [Test]
    public async Task When_an_expired_messages_key_has_no_publication_should_raise_on_the_publication_with_the_applied_age()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var audit = new RoutingKey("audit");
        var orders = new RoutingKey("orders");
        var held = new CloudEventsType("order.held");
        var placed = new CloudEventsType("order.Placed");
        var shipped = new CloudEventsType("order.shipped");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(audit), new InMemoryMessageProducer(bus, new Publication { Topic = audit, MaxAge = TimeSpan.FromMinutes(10) }) },
            { new ProducerKey(orders), new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(20) }) },
            { new ProducerKey(orders, held), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = held, MaxAge = TimeSpan.FromMinutes(10) }) },
            { new ProducerKey(orders, placed), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = placed, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var auditSubscriber = new RecordingSubscriber(notifications.LookupBy(audit));
        var untypedSubscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var heldSubscriber = new RecordingSubscriber(notifications.LookupBy(orders, held));
        var placedSubscriber = new RecordingSubscriber(notifications.LookupBy(orders, placed));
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
                new MessageHeader(new Id("m3"), orders, MessageType.MT_EVENT, type: shipped, timeStamp: runAt.AddMinutes(-15)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(30), context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await placedSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m3"), orders, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await auditSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(await untypedSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(await heldSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

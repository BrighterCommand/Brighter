using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverTypedPublicationNotificationTests
{
    [Test]
    public async Task When_archiving_an_expired_message_of_a_typed_publication_should_raise_expired_on_that_types_channel()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var typeA = new CloudEventsType("order.placed");
        var typeB = new CloudEventsType("order.cancelled");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(orders, typeB), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = typeB, MaxAge = TimeSpan.FromMinutes(10) }) },
            { new ProducerKey(orders, typeA), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = typeA, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriberA = new RecordingSubscriber(notifications.LookupBy(orders, typeA));
        var subscriberB = new RecordingSubscriber(notifications.LookupBy(orders, typeB));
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
                new MessageHeader(new Id("m2"), orders, MessageType.MT_EVENT, type: typeA, timeStamp: runAt.AddMinutes(-30)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await subscriberA.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m2"), orders, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await subscriberB.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

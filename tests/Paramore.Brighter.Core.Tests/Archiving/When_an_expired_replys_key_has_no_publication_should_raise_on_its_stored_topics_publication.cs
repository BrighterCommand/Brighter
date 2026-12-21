using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredReplyStoredTopicFallbackNotificationTests
{
    [Test]
    public async Task When_an_expired_replys_key_has_no_publication_should_raise_on_its_stored_topics_publication()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var replies = new RoutingKey("replies");
        var orders = new RoutingKey("orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { replies, new InMemoryMessageProducer(bus, new Publication { Topic = replies, MaxAge = TimeSpan.FromMinutes(10) }) },
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var repliesSubscriber = new RecordingSubscriber(notifications.LookupBy(replies));
        var ordersSubscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        var header = new MessageHeader(new Id("m1"), replies, MessageType.MT_EVENT, type: new CloudEventsType("order.shipped"), timeStamp: runAt.AddMinutes(-15));
        header.Bag[Message.ProducerTopicHeaderName] = "orders";
        await outbox.AddAsync(new Message(header, new MessageBody("{}")), context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(30), context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await repliesSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m1"), replies, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

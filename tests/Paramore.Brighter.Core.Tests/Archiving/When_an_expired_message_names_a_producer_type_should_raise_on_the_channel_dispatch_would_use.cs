using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverExpiredProducerTypeNotificationTests
{
    [Test]
    public async Task When_an_expired_message_names_a_producer_type_should_raise_on_the_channel_dispatch_would_use()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var replays = new RoutingKey("replays");
        var orders = new RoutingKey("orders");
        var orderCreated = new CloudEventsType("order.created");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { new ProducerKey(replays), new InMemoryMessageProducer(bus, new Publication { Topic = replays }) },
            { new ProducerKey(orders, orderCreated), new InMemoryMessageProducer(bus, new Publication { Topic = orders, Type = orderCreated, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var replaysSubscriber = new RecordingSubscriber(notifications.LookupBy(replays));
        var ordersSubscriber = new RecordingSubscriber(notifications.LookupBy(orders, orderCreated));
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        var header = new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, type: orderCreated, timeStamp: runAt.AddMinutes(-15));
        header.Bag[Message.ProducerTopicHeaderName] = "replays";
        header.Bag[Message.PRODUCER_TYPE_HEADER_NAME] = "";
        await outbox.AddAsync(new Message(header, new MessageBody("{}")), context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(30), context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await replaysSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m1"), orders, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}

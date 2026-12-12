using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class RegistryMaxAgeReadOnceTests
{
    [Fact]
    public async Task When_a_max_age_changes_after_the_registry_is_built_should_raise_expired_on_the_fallback_channel()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var publication = new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) };
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), publication) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        var header = new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, type: new CloudEventsType("order.shipped"), timeStamp: runAt.AddMinutes(-30));
        await outbox.AddAsync(new Message(header, new MessageBody("{}")), context);

        publication.MaxAge = TimeSpan.FromMinutes(60);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        notifications.Dispose();

        //Assert
        Assert.Equal(
            new OutboxNotification(new Id("m1"), orders, OutboxNotificationKind.Expired, null, runAt),
            Assert.Single(await subscriber.ReceivedWhenClosedAsync()));
    }
}

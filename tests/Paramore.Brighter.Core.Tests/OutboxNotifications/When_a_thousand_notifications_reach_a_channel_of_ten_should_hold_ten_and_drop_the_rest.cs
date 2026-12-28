using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class BoundedChannelNotificationTests
{
    [Test]
    public async Task When_a_thousand_notifications_reach_a_channel_of_ten_should_hold_ten_and_drop_the_rest()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 10 });
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        for (var i = 1; i <= 1_000; i++)
        {
            producer.Confirm(new PublishConfirmationResult(false, new Id($"m{i}"), orders, null));
        }
        notifications.Dispose();

        //Assert
        var channel = notifications.LookupBy(orders);
        var received = new List<OutboxNotification>();
        await using var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Count).IsEqualTo(10);
        await Assert.That(channel.DroppedCount).IsEqualTo(990);
        const BindingFlags everyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var memberTypes = typeof(OutboxNotification).GetProperties(everyMember).Select(property => property.PropertyType)
            .Concat(typeof(OutboxNotification).GetFields(everyMember).Select(field => field.FieldType))
            .ToList();
        await Assert.That(memberTypes).DoesNotContain(typeof(Message));
        await Assert.That(memberTypes).DoesNotContain(typeof(MessageBody));
    }
}

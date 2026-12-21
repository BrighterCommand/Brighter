using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class TypedPublicationsOnOneTopicTests
{
    [Test]
    public async Task When_two_typed_publications_share_a_topic_should_give_each_its_own_key_and_channel()
    {
        //Arrange
        var created = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var cancelled = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.cancelled"));
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { created, new InMemoryMessageProducer(bus, new Publication { Topic = created.RoutingKey, Type = created.Type }) },
            { cancelled, new InMemoryMessageProducer(bus, new Publication { Topic = cancelled.RoutingKey, Type = cancelled.Type }) }
        });

        //Act
        var registry = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions());

        //Assert
        await Assert.That(registry.Keys.Count).IsEqualTo(2);
        var createdChannel = registry.LookupBy(created.RoutingKey, created.Type);
        var cancelledChannel = registry.LookupBy(cancelled.RoutingKey, cancelled.Type);
        await Assert.That(cancelledChannel).IsNotSameReferenceAs(createdChannel);
        await Assert.That(createdChannel.Key).IsEqualTo(created);
        await Assert.That(cancelledChannel.Key).IsEqualTo(cancelled);
    }
}

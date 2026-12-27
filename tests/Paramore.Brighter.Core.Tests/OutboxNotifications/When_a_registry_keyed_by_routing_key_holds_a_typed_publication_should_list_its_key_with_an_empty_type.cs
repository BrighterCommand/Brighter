using System.Collections.Generic;
using System.Linq;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryKeyedByRoutingKeyTests
{
    [Test]
    public async Task When_a_registry_keyed_by_routing_key_holds_a_typed_publication_should_list_its_key_with_an_empty_type()
    {
        //Arrange
        var topic = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { topic, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = topic, Type = new CloudEventsType("order.created") }) }
        });

        //Act
        var registry = new OutboxNotificationRegistry(producerRegistry);

        //Assert
        var key = await Assert.That(registry.Keys).HasSingleItem();
        await Assert.That(key).IsEqualTo(new ProducerKey(topic, CloudEventsType.Empty));
        await Assert.That(registry.LookupBy(topic).Key).IsEqualTo(key);
    }
}

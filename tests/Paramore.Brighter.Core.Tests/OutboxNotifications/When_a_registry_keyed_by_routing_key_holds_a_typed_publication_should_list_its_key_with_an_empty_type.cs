using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryKeyedByRoutingKeyTests
{
    [Fact]
    public void When_a_registry_keyed_by_routing_key_holds_a_typed_publication_should_list_its_key_with_an_empty_type()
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
        var key = Assert.Single(registry.Keys);
        Assert.Equal(new ProducerKey(topic, CloudEventsType.Empty), key);
        Assert.Equal(key, registry.LookupBy(topic).Key);
    }
}

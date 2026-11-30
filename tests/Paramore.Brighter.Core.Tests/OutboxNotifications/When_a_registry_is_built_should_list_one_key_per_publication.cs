using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryKeysTests
{
    [Fact]
    public void When_a_registry_is_built_should_list_one_key_per_publication()
    {
        //Arrange
        var orders = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var payments = new ProducerKey(new RoutingKey("payments"), new CloudEventsType("payment.taken"));
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders.RoutingKey, Type = orders.Type }) },
            { payments, new InMemoryMessageProducer(bus, new Publication { Topic = payments.RoutingKey, Type = payments.Type }) }
        });
        var options = new OutboxNotificationOptions { Capacity = 7 };

        //Act
        var registry = new OutboxNotificationRegistry(producerRegistry, options);

        //Assert
        Assert.Equal(2, registry.Keys.Count);
        Assert.Contains(orders, registry.Keys);
        Assert.Contains(payments, registry.Keys);
        foreach (var key in registry.Keys.ToList())
        {
            var channel = Assert.IsType<OutboxNotificationChannel>(registry.LookupBy(key.RoutingKey, key.Type));
            Assert.Equal(key, channel.Key);
            Assert.Equal(7, channel.Capacity);
        }
    }
}

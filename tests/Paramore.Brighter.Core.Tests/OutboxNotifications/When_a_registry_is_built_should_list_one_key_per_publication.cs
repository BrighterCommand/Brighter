using System.Collections.Generic;
using System.Linq;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryKeysTests
{
    [Test]
    public async Task When_a_registry_is_built_should_list_one_key_per_publication()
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
        await Assert.That(registry.Keys.Count).IsEqualTo(2);
        await Assert.That(registry.Keys).Contains(orders);
        await Assert.That(registry.Keys).Contains(payments);
        foreach (var key in registry.Keys.ToList())
        {
            var channel = await Assert.That(registry.LookupBy(key.RoutingKey, key.Type)).IsTypeOf<OutboxNotificationChannel>();
            await Assert.That(channel.Key).IsEqualTo(key);
            await Assert.That(channel.Capacity).IsEqualTo(7);
        }
    }
}

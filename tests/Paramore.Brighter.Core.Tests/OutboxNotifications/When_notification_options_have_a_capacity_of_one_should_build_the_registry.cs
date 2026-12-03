using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class NotificationOptionsLowerBoundTests
{
    [Fact]
    public void When_notification_options_have_a_capacity_of_one_should_build_the_registry()
    {
        //Arrange
        var orders = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders.RoutingKey, Type = orders.Type }) }
        });
        var options = new OutboxNotificationOptions { Capacity = 1 };

        //Act
        var registry = new OutboxNotificationRegistry(producerRegistry, options);

        //Assert
        var channel = Assert.IsType<OutboxNotificationChannel>(Assert.Single(registry.Keys.Select(key => registry.LookupBy(key.RoutingKey, key.Type))));
        Assert.Equal(1, channel.Capacity);
    }
}

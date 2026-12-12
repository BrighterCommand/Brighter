using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class NotificationOptionsCapacityTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(OutboxNotificationOptions.MaxCapacity + 1)]
    public void When_notification_options_have_a_capacity_out_of_range_should_throw_naming_the_setting_and_value(int capacity)
    {
        //Arrange
        var topic = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { topic, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = topic }) }
        });
        var options = new OutboxNotificationOptions { Capacity = capacity };

        //Act
        var exception = Assert.Throws<ConfigurationException>(
            () => new OutboxNotificationRegistry(producerRegistry, options));

        //Assert
        Assert.Contains("Capacity", exception.Message);
        Assert.Contains(capacity.ToString(), exception.Message);
    }
}

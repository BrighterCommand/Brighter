using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class NotificationOptionsCapacityTests
{
    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    [Arguments(OutboxNotificationOptions.MaxCapacity + 1)]
    public async Task When_notification_options_have_a_capacity_out_of_range_should_throw_naming_the_setting_and_value(int capacity)
    {
        //Arrange
        var topic = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { topic, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = topic }) }
        });
        var options = new OutboxNotificationOptions { Capacity = capacity };

        //Act
        var exception = await Assert.That(() => new OutboxNotificationRegistry(producerRegistry, options)).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains("Capacity");
        await Assert.That(exception.Message).Contains(capacity.ToString());
    }
}

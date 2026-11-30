using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryUnknownKeyTests
{
    [Fact]
    public void When_looking_up_an_unknown_key_should_throw_a_configuration_exception_naming_topic_and_type()
    {
        //Arrange
        var known = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { known, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = known.RoutingKey, Type = known.Type }) }
        });
        var registry = new OutboxNotificationRegistry(producerRegistry);

        //Act
        var exception = Assert.Throws<ConfigurationException>(
            () => registry.LookupBy(new RoutingKey("payments"), new CloudEventsType("payment.taken")));

        //Assert
        Assert.Contains("payments", exception.Message);
        Assert.Contains("payment.taken", exception.Message);
    }
}

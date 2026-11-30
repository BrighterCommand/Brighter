using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryWithUnfindableProducerTests
{
    [Fact]
    public void When_a_producer_registry_cannot_find_its_own_producer_should_throw_from_the_constructor()
    {
        //Arrange
        var publication = new Publication { Topic = new RoutingKey("orders"), Type = new CloudEventsType("order.created") };
        var producerRegistry = new ForgetfulProducerRegistry(new InMemoryMessageProducer(new InternalBus(), publication));

        //Act
        var exception = Assert.Throws<ConfigurationException>(() => new OutboxNotificationRegistry(producerRegistry));

        //Assert
        Assert.Contains("orders", exception.Message);
        Assert.Contains("order.created", exception.Message);
    }
}

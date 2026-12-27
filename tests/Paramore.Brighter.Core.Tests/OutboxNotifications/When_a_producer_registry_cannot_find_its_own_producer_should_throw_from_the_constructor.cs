using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryWithUnfindableProducerTests
{
    [Test]
    public async Task When_a_producer_registry_cannot_find_its_own_producer_should_throw_from_the_constructor()
    {
        //Arrange
        var publication = new Publication { Topic = new RoutingKey("orders"), Type = new CloudEventsType("order.created") };
        var producerRegistry = new ForgetfulProducerRegistry(new InMemoryMessageProducer(new InternalBus(), publication));

        //Act
        var exception = await Assert.That(() => new OutboxNotificationRegistry(producerRegistry)).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains("orders");
        await Assert.That(exception.Message).Contains("order.created");
    }
}

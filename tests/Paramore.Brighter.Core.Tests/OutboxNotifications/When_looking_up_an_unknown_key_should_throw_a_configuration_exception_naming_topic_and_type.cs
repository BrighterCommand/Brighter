using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryUnknownKeyTests
{
    [Test]
    public async Task When_looking_up_an_unknown_key_should_throw_a_configuration_exception_naming_topic_and_type()
    {
        //Arrange
        var known = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { known, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = known.RoutingKey, Type = known.Type }) }
        });
        var registry = new OutboxNotificationRegistry(producerRegistry);

        //Act
        var exception = await Assert.That(() => registry.LookupBy(new RoutingKey("payments"), new CloudEventsType("payment.taken"))).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains("payments");
        await Assert.That(exception.Message).Contains("payment.taken");
    }
}

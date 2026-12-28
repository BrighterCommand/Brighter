using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class NotificationOptionsKindsTests
{
    [Test]
    [Arguments(OutboxNotificationKind.None)]
    [Arguments((OutboxNotificationKind)16)]
    public async Task When_notification_options_choose_no_kind_or_an_undefined_kind_should_throw_naming_the_setting(
        OutboxNotificationKind kinds)
    {
        //Arrange
        var topic = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { topic, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = topic }) }
        });
        var options = new OutboxNotificationOptions { Kinds = kinds };

        //Act
        var exception = await Assert.That(() => new OutboxNotificationRegistry(producerRegistry, options)).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains("Kinds");
        await Assert.That(exception.Message).Contains(kinds.ToString());
    }
}

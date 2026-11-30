using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class NotificationOptionsKindsTests
{
    [Theory]
    [InlineData(OutboxNotificationKind.None)]
    [InlineData((OutboxNotificationKind)16)]
    public void When_notification_options_choose_no_kind_or_an_undefined_kind_should_throw_naming_the_setting(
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
        var exception = Assert.Throws<ConfigurationException>(
            () => new OutboxNotificationRegistry(producerRegistry, options));

        //Assert
        Assert.Contains("Kinds", exception.Message);
        Assert.Contains(kinds.ToString(), exception.Message);
    }
}

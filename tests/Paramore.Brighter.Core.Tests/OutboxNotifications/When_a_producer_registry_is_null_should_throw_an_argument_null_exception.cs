using System;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryWithoutProducerRegistryTests
{
    [Fact]
    public void When_a_producer_registry_is_null_should_throw_an_argument_null_exception()
    {
        //Arrange
        IAmAProducerRegistry producerRegistry = null;

        //Act
        var exception = Assert.Throws<ArgumentNullException>(() => new OutboxNotificationRegistry(producerRegistry));

        //Assert
        Assert.Equal("producerRegistry", exception.ParamName);
    }
}

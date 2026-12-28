using System;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryWithoutProducerRegistryTests
{
    [Test]
    public async Task When_a_producer_registry_is_null_should_throw_an_argument_null_exception()
    {
        //Arrange
        IAmAProducerRegistry producerRegistry = null;

        //Act
        var exception = await Assert.That(() => new OutboxNotificationRegistry(producerRegistry)).ThrowsExactly<ArgumentNullException>();

        //Assert
        await Assert.That(exception.ParamName).IsEqualTo("producerRegistry");
    }
}

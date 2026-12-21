using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class RegistryDisposeTests
{
    [Test]
    public async Task When_an_unattached_registry_is_disposed_should_end_a_waiting_read()
    {
        //Arrange
        var key = new ProducerKey(new RoutingKey("orders"), new CloudEventsType("order.created"));
        var producerRegistry = new ProducerRegistry(new Dictionary<ProducerKey, IAmAMessageProducer>
        {
            { key, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = key.RoutingKey, Type = key.Type }) }
        });
        var registry = new OutboxNotificationRegistry(producerRegistry);
        var channel = registry.LookupBy(key.RoutingKey, key.Type);
        var received = 0;
        var reading = Task.Run(async () =>
        {
            await foreach (var _ in channel.ReadAllAsync(CancellationToken.None))
                received++;
        });
        await Task.Delay(100);
        await Assert.That(reading.IsCompleted).IsFalse();

        //Act
        registry.Dispose();

        //Assert
        await reading.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(received).IsEqualTo(0);
    }
}

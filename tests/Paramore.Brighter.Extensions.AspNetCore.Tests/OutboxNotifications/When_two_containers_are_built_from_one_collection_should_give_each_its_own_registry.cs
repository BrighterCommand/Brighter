#region Licence
/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class TwoContainersRegistryTests
{
    [Test]
    public async Task When_two_containers_are_built_from_one_collection_should_give_each_its_own_registry()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders }) }
        });
        var services = new ServiceCollection();
        services.AddBrighter()
            .AddProducers(configure => configure.ProducerRegistry = producerRegistry)
            .UseOutboxNotifications();
        using var first = services.BuildServiceProvider();
        using var second = services.BuildServiceProvider();

        //Act
        var firstMediator = first.GetRequiredService<IAmAnOutboxProducerMediator>();
        var secondMediator = second.GetRequiredService<IAmAnOutboxProducerMediator>();

        //Assert
        await Assert.That(firstMediator).IsNotNull();
        await Assert.That(secondMediator).IsNotNull();
        await Assert.That(second.GetRequiredService<IAmAnOutboxNotificationRegistry>()).IsNotSameReferenceAs(first.GetRequiredService<IAmAnOutboxNotificationRegistry>());
    }
}

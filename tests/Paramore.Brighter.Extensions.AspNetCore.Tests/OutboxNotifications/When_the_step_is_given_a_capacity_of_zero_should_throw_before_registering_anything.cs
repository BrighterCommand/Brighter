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
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class OutboxNotificationStepCapacityValidationTests
{
    [Test]
    public async Task When_the_step_is_given_a_capacity_of_zero_should_throw_before_registering_anything()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders }) }
        });
        var services = new ServiceCollection();
        var brighterBuilder = services.AddBrighter()
            .AddProducers(configure => configure.ProducerRegistry = producerRegistry);
        var registrationsBefore = services.ToList();

        //Act
        var exception = await Assert.That(() => brighterBuilder.UseOutboxNotifications(options => options.Capacity = 0)).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains("Capacity");
        await Assert.That(services.SequenceEqual(registrationsBefore)).IsTrue();
    }
}

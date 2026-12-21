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

using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.AspNetCore.Tests.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class MaxAgeWithoutArchiverWarningTests
{
    [Test]
    public async Task When_a_max_age_is_set_without_the_archiver_should_warn_once_naming_the_topic()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            {
                orders,
                new InMemoryMessageProducer(
                    new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) })
            }
        });
        var capturingProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(capturingProvider));
        services.AddBrighter()
            .AddProducers(configure => configure.ProducerRegistry = producerRegistry);
        using var provider = services.BuildServiceProvider();

        //Act
        var mediator = provider.GetRequiredService<IAmAnOutboxProducerMediator>();

        //Assert
        await Assert.That(mediator).IsNotNull();
        await Assert.That(capturingProvider.Entries.Where(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("orders"))).HasSingleItem();
    }
}

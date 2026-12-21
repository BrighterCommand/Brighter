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
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class InvalidNotificationOptionsValidationTests
{
    [Test]
    [Arguments(0, OutboxNotificationKind.All, "Capacity", true)]
    [Arguments(0, OutboxNotificationKind.All, "Capacity", false)]
    [Arguments(5, OutboxNotificationKind.None, "Kinds", true)]
    [Arguments(5, OutboxNotificationKind.None, "Kinds", false)]
    public async Task When_validate_pipelines_runs_with_invalid_notification_options_should_not_start_the_host(
        int capacity, OutboxNotificationKind kinds, string invalidSetting, bool throwOnError)
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            {
                orders,
                new InMemoryMessageProducer(
                    new InternalBus(), new Publication { Topic = orders, RequestType = typeof(FailingPostCommand) })
            }
        });
        var started = false;

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(async () =>
        {
            using var host = new HostBuilder()
                .ConfigureServices(services => services.AddBrighter()
                    .AddProducers(configure => configure.ProducerRegistry = producerRegistry)
                    .UseOutboxNotifications(options =>
                    {
                        options.Capacity = capacity;
                        options.Kinds = kinds;
                    })
                    .ValidatePipelines(throwOnError: throwOnError))
                .Build();
            await host.StartAsync();
            started = true;
            await host.StopAsync();
        });

        //Assert
        await Assert.That(started).IsFalse();
        var configurationException = exception as ConfigurationException ?? exception?.InnerException as ConfigurationException;
        await Assert.That(configurationException).IsNotNull();
        await Assert.That(configurationException.Message).Contains(invalidSetting);
    }
}

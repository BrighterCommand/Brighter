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
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class OutboxNotificationStepHostedSubscriberTests
{
    [Test]
    public async Task When_the_step_is_used_and_a_post_fails_should_notify_a_hosted_subscriber()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var failure = new InvalidOperationException("broker unavailable");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            {
                orders,
                new AlwaysFailingProducerAsync(
                    new Publication { Topic = orders, RequestType = typeof(FailingPostCommand) }, failure)
            }
        });
        using var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddBrighter()
                    .AddProducers(configure => configure.ProducerRegistry = producerRegistry)
                    .UseOutboxNotifications();
                services.AddSingleton(provider => new FirstNotificationSubscriber(
                    provider.GetRequiredService<IAmAnOutboxNotificationRegistry>(), orders));
                services.AddHostedService(provider => provider.GetRequiredService<FirstNotificationSubscriber>());
            })
            .Build();
        var commandProcessor = host.Services.GetRequiredService<IAmACommandProcessor>();
        await host.StartAsync();
        var subscriber = host.Services.GetRequiredService<FirstNotificationSubscriber>();
        var command = new FailingPostCommand();

        //Act
        await commandProcessor.PostAsync(command);

        //Assert
        var notification = await subscriber.First.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(notification.MessageId).IsEqualTo(command.Id);
        await Assert.That(notification.Topic).IsEqualTo(orders);
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
        await Assert.That(notification.Exception).IsSameReferenceAs(failure);

        await host.StopAsync();
    }
}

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class ApplicationProducersConfigurationNotificationTests
{
    [Test]
    public async Task When_an_application_registers_its_own_producers_configuration_should_receive_notifications()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var outbox = new InMemoryOutbox(TimeProvider.System);
        var applicationConfiguration = new ProducersConfiguration
        {
            ProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
            {
                {
                    orders,
                    new AlwaysFailingProducerAsync(
                        new Publication { Topic = orders, RequestType = typeof(FailingPostCommand) },
                        new InvalidOperationException("broker unavailable"))
                }
            }),
            Outbox = outbox
        };
        var services = new ServiceCollection();
        services.AddSingleton<IAmProducersConfiguration>(applicationConfiguration);
        services.AddBrighter()
            .AddProducers(_ => applicationConfiguration)
            .UseOutboxNotifications();
        using var provider = services.BuildServiceProvider();
        var commandProcessor = provider.GetRequiredService<IAmACommandProcessor>();
        var channel = provider.GetRequiredService<IAmAnOutboxNotificationRegistry>().LookupBy(orders);
        await outbox.AddAsync(
            new Message(new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT), new MessageBody("{}")),
            new RequestContext());

        //Act
        await commandProcessor.ClearOutboxAsync([new Id("m1")]);

        //Assert
        using var bounded = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var reader = channel.ReadAllAsync(bounded.Token).GetAsyncEnumerator(bounded.Token);
        await Assert.That(await reader.MoveNextAsync()).IsTrue();
        await Assert.That(reader.Current.MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(reader.Current.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
    }
}

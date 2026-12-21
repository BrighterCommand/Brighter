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
using Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class SuccessfulSweepOnDependencyInjectionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_a_sweep_succeeds_on_the_di_path_should_raise_nothing(bool useBulk)
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var publication = new Publication { Topic = orders };
        IAmAMessageProducer nonConfirmingProducer = useBulk
            ? new NonConfirmingBulkProducerAsync(publication)
            : new NonConfirmingProducerAsync(publication);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, nonConfirmingProducer }
        });
        var outbox = new InMemoryOutbox(TimeProvider.System);
        var services = new ServiceCollection();
        services.AddBrighter()
            .AddProducers(configure =>
            {
                configure.ProducerRegistry = producerRegistry;
                configure.Outbox = outbox;
            })
            .UseOutboxNotifications();
        var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<IAmAnOutboxProducerMediator>();
        var channel = provider.GetRequiredService<IAmAnOutboxNotificationRegistry>().LookupBy(orders);
        var reading = Task.Run(async () =>
        {
            var received = new List<OutboxNotification>();
            await foreach (var notification in channel.ReadAllAsync())
                received.Add(notification);
            return received;
        });
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT), new MessageBody("{}")),
            context);
        await outbox.AddAsync(
            new Message(new MessageHeader(new Id("m2"), orders, MessageType.MT_EVENT), new MessageBody("{}")),
            context);

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, useBulk, context);

        //Assert
        await Assert.That(await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context)).IsEmpty();
        await provider.DisposeAsync();
        await Assert.That(await reading.WaitAsync(TimeSpan.FromSeconds(5))).IsEmpty();
    }
}

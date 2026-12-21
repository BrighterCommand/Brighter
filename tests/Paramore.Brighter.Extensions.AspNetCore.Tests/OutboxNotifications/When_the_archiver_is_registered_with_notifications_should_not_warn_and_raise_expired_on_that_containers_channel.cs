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
using System.Transactions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.AspNetCore.Tests.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests.OutboxNotifications;

public class ArchiverWithNotificationsRegistrationTests
{
    [Test]
    public async Task When_the_archiver_is_registered_with_notifications_should_not_warn_and_raise_expired_on_that_containers_channel()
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
        var outbox = new InMemoryOutbox(TimeProvider.System);
        var capturingProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(capturingProvider));
        services.AddBrighter()
            .AddProducers(configure =>
            {
                configure.ProducerRegistry = producerRegistry;
                configure.Outbox = outbox;
            })
            .UseOutboxNotifications()
            .UseOutboxArchiver<CommittableTransaction>(new NullOutboxArchiveProvider());
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IAmAnOutboxProducerMediator>();
        var channel = provider.GetRequiredService<IAmAnOutboxNotificationRegistry>().LookupBy(orders);
        var archiver = provider.GetRequiredService<OutboxArchiver<Message, CommittableTransaction>>();
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(
                    new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: DateTimeOffset.UtcNow.AddMinutes(-30)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That(capturingProvider.Entries).DoesNotContain(entry => entry.Level == LogLevel.Warning);
        await Assert.That(await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context)).IsEmpty();
        using var bounded = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var reader = channel.ReadAllAsync(bounded.Token).GetAsyncEnumerator(bounded.Token);
        await Assert.That(await reader.MoveNextAsync()).IsTrue();
        await Assert.That(reader.Current.MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(reader.Current.Topic).IsEqualTo(orders);
        await Assert.That(reader.Current.Kind).IsEqualTo(OutboxNotificationKind.Expired);
    }
}

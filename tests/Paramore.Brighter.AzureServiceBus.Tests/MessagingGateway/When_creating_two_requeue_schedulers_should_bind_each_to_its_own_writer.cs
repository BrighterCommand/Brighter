#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Linq;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class AzureServiceBusRetryPublicationBindingTests
{
    [Test]
    public async Task When_creating_two_requeue_schedulers_should_bind_each_to_its_own_writer()
    {
        await using var client = new InMemoryRetryServiceBusClient(ServiceBusModelFactory.ServiceBusReceivedMessage());
        IAmAnAzureServiceBusRequeueSchedulerFactory factory = new AzureServiceBusRequeueScheduler(client);
        IAmAMessageRequeueSchedulerAsync Bind(string name) =>
            (IAmAMessageRequeueSchedulerAsync)factory.CreateRequeueScheduler(new AzureServiceBusPublication
            {
                MapToWire = (_, packet) => { packet.Subject = name; return packet; }
            });
        var first = Bind("first");
        var second = Bind("second");
        var original = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("order"));

        await first.RequeueAsync(original, new ChannelName("queue-a"), TimeSpan.Zero);
        await second.RequeueAsync(original, new ChannelName("queue-b"), TimeSpan.Zero);

        await Assert.That(client.Scheduled.Select(delivery => delivery.Message.Subject)).IsEquivalentTo(new[] { "first", "second" }, CollectionOrdering.Matching);
        await Assert.That(client.Scheduled.Select(delivery => delivery.Queue)).IsEquivalentTo(new[] { "queue-a", "queue-b" }, CollectionOrdering.Matching);
    }
}

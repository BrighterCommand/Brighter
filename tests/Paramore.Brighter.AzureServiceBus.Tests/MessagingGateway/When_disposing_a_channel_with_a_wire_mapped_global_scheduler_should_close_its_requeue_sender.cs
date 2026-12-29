#region Licence
/* The MIT License (MIT)
Copyright © 2026 Jonny Olliff-Lee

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

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessageScheduler.Azure;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Polly.Registry;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class AzureServiceBusWireMappedSchedulerDisposalTests
{
    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 0)]
    public async Task When_disposing_a_channel_with_a_wire_mapped_global_scheduler_should_close_its_requeue_sender(
        bool wireMapped, int expectedCloseCount)
    {
        //Arrange
        var delivery = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: new BinaryData("claim checks"), messageId: "original",
            lockTokenGuid: Guid.NewGuid(), lockedUntil: DateTimeOffset.UtcNow.AddMinutes(1),
            properties: new Dictionary<string, object> { ["MessageType"] = "MT_COMMAND" });
        var client = new InMemoryRetryServiceBusClient(delivery);
        var processor = new CommandProcessor(new SubscriberRegistry(),
            new SimpleHandlerFactoryAsync(_ => throw new InvalidOperationException()),
            new InMemoryRequestContextFactory(), new DefaultPolicy(),
            new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory());
        var publication = new AzureServiceBusPublication { RequeueScheduler = RequeueSchedulerMode.Global };
        if (wireMapped) publication.MapToWire = (_, wire) => wire;
        var factory = new AzureServiceBusChannelFactory(new AzureServiceBusConsumerFactory(client, publication))
        {
            Scheduler = new AzureServiceBusSchedulerFactory(client, new RoutingKey("scheduler")).Create(processor)
        };
        var subscription = new AzureServiceBusSubscription(
            new SubscriptionName("claims"), new ChannelName("claims"), new RoutingKey("claims"),
            requestType: typeof(ASBTestCommand), timeOut: TimeSpan.FromSeconds(1),
            messagePumpType: MessagePumpType.Proactor, makeChannels: OnMissingChannel.Assume,
            subscriptionConfiguration: new AzureServiceBusSubscriptionConfiguration { UseServiceBusQueue = true });
        var channel = await factory.CreateAsyncChannelAsync(subscription);
        var message = await channel.ReceiveAsync(TimeSpan.FromSeconds(1));
        await channel.RequeueAsync(message, TimeSpan.Zero);
        var requeueSender = await Assert.That(client.Senders.Skip(1)).HasSingleItem();

        //Act
        await channel.DisposeAsync();

        //Assert
        await Assert.That(requeueSender.CloseCount).IsEqualTo(expectedCloseCount);
    }
}

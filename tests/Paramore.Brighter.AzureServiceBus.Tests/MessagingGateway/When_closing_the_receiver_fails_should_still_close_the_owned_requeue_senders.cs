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
using System.Text;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class AzureServiceBusConsumerFaultedDisposalTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_closing_the_receiver_fails_should_still_close_the_owned_requeue_senders(bool synchronous)
    {
        //Arrange
        var client = new InMemoryRetryServiceBusClient(ServiceBusModelFactory.ServiceBusReceivedMessage());
        var scheduler = new AzureServiceBusRequeueScheduler(client);
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("claims"), MessageType.MT_COMMAND),
            new MessageBody(Encoding.UTF8.GetBytes("claim checks")));
        await scheduler.RequeueAsync(message, new ChannelName("claims"), TimeSpan.Zero);
        var requeueSender = await Assert.That(client.Senders).HasSingleItem();

        var closeFailure = new ServiceBusException("The link has faulted", ServiceBusFailureReason.ServiceCommunicationProblem);
        var receiver = new FakeServiceBusReceiverWrapper { CloseException = closeFailure };
        var subscription = new AzureServiceBusSubscription(
            new SubscriptionName("claims"), new ChannelName("claims"), new RoutingKey("claims"),
            requestType: typeof(ASBTestCommand), messagePumpType: MessagePumpType.Proactor,
            makeChannels: OnMissingChannel.Assume,
            subscriptionConfiguration: new AzureServiceBusSubscriptionConfiguration { UseServiceBusQueue = true });
        var consumer = new AzureServiceBusQueueConsumer(subscription, scheduler, new FakeAdministrationClient(),
            new FakeServiceBusReceiverProvider(receiver), ownsRequeueScheduler: true);
        await consumer.ReceiveAsync(TimeSpan.FromMilliseconds(1));

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(async () =>
        {
            if (synchronous) consumer.Dispose();
            else await consumer.DisposeAsync();
        });

        //Assert
        await Assert.That(error).IsSameReferenceAs(closeFailure);
        await Assert.That(requeueSender.CloseCount).IsEqualTo(1);
    }
}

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
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessageScheduler.Azure;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class AzureSchedulerRequeueSenderDisposalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_disposing_the_azure_scheduler_should_close_its_requeue_senders(bool synchronous)
    {
        //Arrange
        var client = new InMemoryRetryServiceBusClient(ServiceBusModelFactory.ServiceBusReceivedMessage());
        var processor = new CommandProcessor(new SubscriberRegistry(),
            new SimpleHandlerFactoryAsync(_ => throw new InvalidOperationException()),
            new InMemoryRequestContextFactory(), new DefaultPolicy(),
            new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory());
        var scheduler = new AzureServiceBusSchedulerFactory(client, new RoutingKey("scheduler")).Create(processor);
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("claims"), MessageType.MT_COMMAND),
            new MessageBody(Encoding.UTF8.GetBytes("claim checks")));
        await ((IAmAMessageRequeueSchedulerAsync)scheduler).RequeueAsync(message, new ChannelName("claims"), TimeSpan.Zero);
        var factorySender = client.Senders[0];
        var requeueSender = client.Senders[1];

        //Act
        if (synchronous) Assert.IsAssignableFrom<IDisposable>(scheduler).Dispose();
        else await Assert.IsAssignableFrom<IAsyncDisposable>(scheduler).DisposeAsync();

        //Assert
        Assert.Equal(1, requeueSender.CloseCount);
        Assert.Equal(0, factorySender.CloseCount);
    }
}

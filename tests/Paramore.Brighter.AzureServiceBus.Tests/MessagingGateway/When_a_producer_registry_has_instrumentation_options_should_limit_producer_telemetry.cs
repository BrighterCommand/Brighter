#region Licence
/* The MIT License (MIT)
Copyright © 2026 Brighter Contributors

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
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Paramore.Brighter.Observability;
using Xunit;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class ProducerInstrumentationOptionsTests
{
    [Theory]
    [InlineData(false, InstrumentationOptions.None)]
    [InlineData(true, InstrumentationOptions.None)]
    [InlineData(false, InstrumentationOptions.Messaging)]
    [InlineData(true, InstrumentationOptions.Messaging)]
    [InlineData(false, InstrumentationOptions.All)]
    [InlineData(true, InstrumentationOptions.All)]
    public async Task When_a_producer_registry_has_instrumentation_options_should_limit_producer_telemetry(
        bool useQueue, InstrumentationOptions options)
    {
        //Arrange
        await using var client = new InMemoryRetryServiceBusClient(ServiceBusModelFactory.ServiceBusReceivedMessage());
        var publication = new AzureServiceBusPublication
        {
            Topic = new RoutingKey("orders"),
            MakeChannels = OnMissingChannel.Assume,
            UseServiceBusQueue = useQueue
        };
        using var registry = new AzureServiceBusProducerRegistryFactory(client, [publication], 10, options).Create();
        var producer = (IAmAMessageProducerAsync)registry.Producers.Single();
        using var span = new Activity("send").Start();
        producer.Span = span;
        var message = new Message(new MessageHeader(Id.Random(), publication.Topic, MessageType.MT_EVENT),
            new MessageBody("order"));

        //Act
        await producer.SendWithDelayAsync(message, TimeSpan.FromMinutes(1));

        //Assert
        Assert.Single(client.Scheduled);
        var tags = Assert.Single(span.Events).Tags.Select(tag => tag.Key).ToArray();
        Assert.Equal(options.HasFlag(InstrumentationOptions.Messaging),
            tags.Contains(BrighterSemanticConventions.MessageHeaders));
        Assert.Equal(options.HasFlag(InstrumentationOptions.RequestBody),
            tags.Contains(BrighterSemanticConventions.MessageBody));
    }
}

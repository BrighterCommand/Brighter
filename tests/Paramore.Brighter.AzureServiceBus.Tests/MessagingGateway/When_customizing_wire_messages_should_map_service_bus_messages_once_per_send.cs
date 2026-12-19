#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Xunit;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_customizing_wire_messages_should_map_service_bus_messages_once_per_send(bool bulk)
    {
        //Arrange
        var calls = 0;
        var publication = new AzureServiceBusPublication
        {
            MakeChannels = OnMissingChannel.Assume,
            WireMapping = new WireMessageMapping().Map(WireField.TraceParent, WireTarget.Attribute("external-trace")),
            MapToWire = (message, wire) =>
            {
                calls++;
                wire.ApplicationProperties["external-id"] = message.Id.Value;
                Assert.Equal(message.Header.TraceParent.Value, wire.ApplicationProperties["external-trace"]);
                wire.Body = BinaryData.FromString("foreign body");
                return wire;
            }
        };
        using var source = new ActivitySource("AzureServiceBusWireMappingTests");
        using var tracing = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).Build();
        using var span = source.StartActivity("send");
        var sender = new FakeServiceBusSenderWrapper { TryAddMessageCallBack = _ => false };
        using var producer = new AzureServiceBusQueueMessageProducer(new FakeAdministrationClient(),
            new FakeServiceBusSenderProvider(sender), publication) { Span = span };
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("order"));

        //Act
        if (bulk)
        {
            var batches = await producer.CreateBatchesAsync([message], default);
            await producer.SendAsync(Assert.Single(batches), default);
        }
        else
        {
            await producer.SendAsync(message);
        }

        //Assert
        var sent = Assert.Single(sender.SentMessages);
        Assert.Equal(1, calls);
        Assert.Equal(message.Id.Value, sent.ApplicationProperties["external-id"]);
        Assert.Equal("foreign body", sent.Body.ToString());
        Assert.Equal(span!.Id, sent.ApplicationProperties["external-trace"]);
        Assert.False(sent.ApplicationProperties.ContainsKey("cloudevents:traceparent"));
    }
}

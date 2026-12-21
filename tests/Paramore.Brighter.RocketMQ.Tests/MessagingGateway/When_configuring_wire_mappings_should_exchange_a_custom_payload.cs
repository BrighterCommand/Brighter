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

#nullable enable

using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.MessagingGateway.RocketMQ;
using Paramore.Brighter.RocketMQ.Tests.TestDoubles;

namespace Paramore.Brighter.RocketMQ.Tests.MessagingGateway;

[Property("Category", "RocketMQ")]
public class RocketMQWireMappingTests
{
    [Test]
    public async Task When_configuring_wire_mappings_should_exchange_a_custom_payload()
    {
        //Arrange
        using var tracerProvider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("wire-mapping").SetIdFormat(ActivityIdFormat.W3C).Start();
        var provider = new RocketMqMessageGatewayProvider();
        var topic = new RoutingKey("orders");
        var tag = $"mapping{Guid.NewGuid():N}";
        var subscription = new RocketMqSubscription<MyCommand>(new SubscriptionName(tag), new ChannelName(tag), topic,
            consumerGroup: tag, messagePumpType: MessagePumpType.Proactor, filter: new Org.Apache.Rocketmq.FilterExpression(tag));
        var publication = provider.CreatePublication(topic);
        publication.Tag = tag;
        publication.MapToWire = (message, wire) => new Org.Apache.Rocketmq.Message.Builder()
            .SetTopic(wire.Topic)
            .SetTag(tag)
            .SetBody(Encoding.UTF8.GetBytes(message.Header.Subject!))
            .AddProperty("order-id", message.Id.Value)
            .AddProperty("trace-context", message.Header.TraceParent!.Value)
            .Build();
        subscription.MapFromWire = wire => new Message(
            new MessageHeader(new Id(wire.Properties["order-id"]), topic, MessageType.MT_EVENT, traceParent: wire.Properties["trace-context"]),
            new MessageBody($"decoded:{Encoding.UTF8.GetString(wire.Body)}"));
        var sent = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "order-17"),
            new MessageBody("internal payload"));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(publication);
            producer.Span = activity;

            //Act
            await producer.SendAsync(sent);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            await Assert.That(received.Id).IsEqualTo(sent.Id);
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(activity.Id);
            await Assert.That(received.Body.Value).IsEqualTo("decoded:order-17");
            await Assert.That(received.Header.Bag["ReceiptHandle"]).IsTypeOf<Org.Apache.Rocketmq.MessageView>();
            await channel.AcknowledgeAsync(received);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}

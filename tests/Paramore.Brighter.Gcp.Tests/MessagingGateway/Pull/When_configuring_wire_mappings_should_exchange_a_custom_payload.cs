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
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Google.Protobuf;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.GcpPubSub;

namespace Paramore.Brighter.Gcp.Tests.MessagingGateway.Pull;

[Property("Category", "GcpPubSubPull")]
public class GcpWireMappingTests
{
    [Test]
    [Arguments(SubscriptionMode.Pull)]
    [Arguments(SubscriptionMode.Stream)]
    public async Task When_configuring_wire_mappings_should_exchange_a_custom_payload(SubscriptionMode mode)
    {
        //Arrange
        using var tracerProvider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("wire-mapping").SetIdFormat(ActivityIdFormat.W3C).Start();
        var provider = new GcpPullMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var name = provider.GetOrCreateChannelName();
        var subscription = new GcpPubSubSubscription<MyCommand>(new SubscriptionName(name.Value), name, topic,
            messagePumpType: MessagePumpType.Proactor, subscriptionMode: mode);
        var publication = provider.CreatePublication(topic);
        publication.MapToWire = (message, wire) =>
        {
            wire.Attributes.Remove(HeaderNames.TraceParent);
            wire.Attributes["trace-context"] = message.Header.TraceParent!.Value;
            wire.Data = ByteString.CopyFromUtf8(message.Header.Subject!);
            return wire;
        };
        subscription.MapFromWire = wire =>
        {
            var normalized = wire.Clone();
            normalized.Attributes[HeaderNames.TraceParent] = wire.Attributes["trace-context"];
            normalized.Data = ByteString.CopyFromUtf8($"decoded:{wire.Data.ToStringUtf8()}");
            return normalized;
        };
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
            if (mode == SubscriptionMode.Pull)
                await ((IAmABulkMessageProducerAsync)producer).SendAsync(new MessageBatch([sent]), default);
            else
                await producer.SendAsync(sent);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            await Assert.That(received.Id).IsEqualTo(sent.Id);
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(activity.Id);
            await Assert.That(received.Body.Value).IsEqualTo("decoded:order-17");
            if (mode == SubscriptionMode.Pull)
                await Assert.That(received.Header.Bag["ReceiptHandle"]).IsTypeOf<string>();
            else
                await Assert.That(received.Header.Bag["ReceiptHandle"]).IsTypeOf<GcpStreamMessage>();
            await channel.AcknowledgeAsync(received);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}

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
using System.Threading;
using System.Threading.Tasks;
using Google.Api.Gax;
using Google.Cloud.PubSub.V1;
using Paramore.Brighter.Gcp.Tests.Helper;

namespace Paramore.Brighter.Gcp.Tests.MessagingGateway.Pull;

[Property("Category", "GcpPubSubPull")]
public class DefaultPubSubWireFormatTests
{
    [Test]
    public async Task When_publishing_with_defaults_should_preserve_the_pubsub_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7", subject: "invoice"), new MessageBody("order placed"));
        message.Header.Bag["tenant"] = "north";

        var provider = new GcpPullMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var name = provider.GetOrCreateChannelName();
        var subscription = provider.CreateSubscription(topic, name, OnMissingChannel.Create);
        message.Header.Topic = topic;
        var channel = await provider.CreateChannelAsync(subscription);
        var producer = await provider.CreateProducerAsync(provider.CreatePublication(topic));
        try
        {
            var observer = await new SubscriberServiceApiClientBuilder { EmulatorDetection = EmulatorDetection.EmulatorOrProduction }.BuildAsync();
            var sub = Google.Cloud.PubSub.V1.SubscriptionName.FromProjectSubscription(GatewayFactory.GetProjectId(), name.Value);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await producer.SendAsync(message, timeout.Token);
            var response = await observer.PullAsync(new PullRequest { SubscriptionAsSubscriptionName = sub, MaxMessages = 1 }, timeout.Token);
            var delivery = await Assert.That(response.ReceivedMessages).HasSingleItem();
            var packet = delivery.Message;

            await Assert.That(packet.Data.ToStringUtf8()).IsEqualTo("order placed");
            await Assert.That(packet.Attributes["ce-id"]).IsEqualTo("order-42");
            await Assert.That(packet.Attributes["CorrelationId"]).IsEqualTo("batch-7");
            await Assert.That(packet.Attributes["tenant"]).IsEqualTo("north");
            await observer.AcknowledgeAsync(sub, [delivery.AckId], timeout.Token);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}

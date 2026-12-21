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
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.GcpPubSub;

namespace Paramore.Brighter.Gcp.Tests.MessagingGateway.Pull;

[Property("Category", "GcpPubSubPull")]
public class GcpWireMappingFailureTests
{
    public enum MappingFailure
    {
        CallbackThrows,
        CallbackCancels,
        InvalidJsonBody
    }

    [Test]
    [Arguments(SubscriptionMode.Pull, MappingFailure.CallbackThrows)]
    [Arguments(SubscriptionMode.Pull, MappingFailure.CallbackCancels)]
    [Arguments(SubscriptionMode.Pull, MappingFailure.InvalidJsonBody)]
    [Arguments(SubscriptionMode.Stream, MappingFailure.CallbackThrows)]
    [Arguments(SubscriptionMode.Stream, MappingFailure.CallbackCancels)]
    [Arguments(SubscriptionMode.Stream, MappingFailure.InvalidJsonBody)]
    public async Task When_a_wire_mapper_rejects_a_delivery_should_return_a_settleable_failure_and_continue(SubscriptionMode mode, MappingFailure failureMode)
    {
        //Arrange
        var provider = new GcpPullMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var name = provider.GetOrCreateChannelName();
        var subscription = new GcpPubSubSubscription<MyCommand>(new SubscriptionName(name.Value), name, topic,
            bufferSize: 2, messagePumpType: MessagePumpType.Proactor, subscriptionMode: mode);
        if (failureMode == MappingFailure.InvalidJsonBody)
            subscription.WireMapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject"));
        else
            subscription.MapFromWire = wire =>
            {
                if (wire.Data.ToStringUtf8() != "bad")
                    return wire;

                wire.Data = Google.Protobuf.ByteString.Empty;
                throw failureMode == MappingFailure.CallbackCancels ? new OperationCanceledException() : new FormatException("Unrecognized envelope");
            };
        var bad = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("bad"));
        var good = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("""{"subject":"good"}"""));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(provider.CreatePublication(topic));
            await producer.SendAsync(bad);
            await producer.SendAsync(good);

            //Act
            var deliveries = new[]
            {
                await channel.ReceiveAsync(TimeSpan.FromSeconds(20)),
                await channel.ReceiveAsync(TimeSpan.FromSeconds(20))
            };

            //Assert
            var failure = deliveries.Single(message => message.Id == bad.Id);
#pragma warning disable CS0618 // MT_UNACCEPTABLE is the message pump control signal for an unreadable delivery.
            await Assert.That(failure.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(failure.Body.Value).IsEqualTo("bad");
            await Assert.That(deliveries.Single(message => message.Id == good.Id).Body.Value).IsEqualTo(good.Body.Value);
            foreach (var delivery in deliveries)
            {
                await Assert.That(delivery.Header.Bag.Keys).Contains("ReceiptHandle");
                await channel.AcknowledgeAsync(delivery);
            }
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}

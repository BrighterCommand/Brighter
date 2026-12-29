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
using System.Text.Json;
using Paramore.Brighter.MessagingGateway.Redis;

namespace Paramore.Brighter.Redis.Tests.MessagingGateway;

[NotInParallel("Redis Shared Pool")]
public class RedisWireRetryIsolationTests
{
    [Test]
    public async Task When_requeueing_a_mapped_message_should_preserve_other_subscribers_payloads()
    {
        //Arrange
        var gateway = new RedisMessageGatewayProvider();
        var topic = gateway.GetOrCreateRoutingKey();
        var publication = gateway.CreatePublication(topic);
        var subscriber = gateway.CreateSubscription(topic, gateway.GetOrCreateChannelName(), OnMissingChannel.Create);
        var peer = gateway.CreateSubscription(topic, gateway.GetOrCreateChannelName(), OnMissingChannel.Create);
        subscriber.MapToWire = (_, envelope) => JsonSerializer.Serialize(new { retry = envelope });
        subscriber.MapFromWire = wire =>
        {
            if (!wire.StartsWith("{", StringComparison.Ordinal))
                return wire;
            using var document = JsonDocument.Parse(wire);
            return document.RootElement.GetProperty("retry").GetString()!;
        };
        using var retryChannel = gateway.CreateChannel(subscriber);
        using var peerChannel = gateway.CreateChannel(peer);
        using var producer = gateway.CreateProducer(publication);
        var message = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order placed"));
        try
        {
            producer.Send(message);

            //Act
            var first = retryChannel.Receive(TimeSpan.FromSeconds(3));
            await Assert.That(retryChannel.Requeue(first, TimeSpan.Zero)).IsTrue();
            var peerMessage = peerChannel.Receive(TimeSpan.FromSeconds(3));
            var retry = retryChannel.Receive(TimeSpan.FromSeconds(3));

            //Assert
            await Assert.That(peerMessage.Id).IsEqualTo(message.Id);
            await Assert.That(retry.Id).IsEqualTo(message.Id);
            peerChannel.Acknowledge(peerMessage);
            retryChannel.Acknowledge(retry);
        }
        finally
        {
            retryChannel.Purge();
            peerChannel.Purge();
        }
    }
}

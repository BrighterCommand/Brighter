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
using Paramore.Brighter.MessagingGateway.MsSql;

namespace Paramore.Brighter.MSSQL.Tests.MessagingGateway;

public class MsSqlWireMappingFailureTests
{
    [Test]
    [Arguments("malformed")]
    [Arguments("cancelled")]
    [Arguments("null")]
    public async Task When_the_inbound_wire_mapping_fails_should_preserve_the_payload_for_rejection(string failure)
    {
        //Arrange
        const string FOREIGN_PAYLOAD = "\"unsupported-schema\"";
        var gateway = new MsSqlMessageGatewayProvider();
        var topic = gateway.GetOrCreateRoutingKey();
        var publication = new MsSqlQueuePublication { Topic = topic, MakeChannels = OnMissingChannel.Assume };
        publication.MapToWire = (_, _) => FOREIGN_PAYLOAD;
        var subscription = gateway.CreateSubscription(topic, gateway.GetOrCreateChannelName(), OnMissingChannel.Create);
        subscription.MapFromWire = _ => failure switch
        {
            "cancelled" => throw new OperationCanceledException(),
            "null" => null!,
            _ => throw new FormatException("Unsupported wire schema")
        };
        var channel = gateway.CreateChannel(subscription);
        var producer = gateway.CreateProducer(publication);
        try
        {
            producer.Send(new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order placed")));

            //Act
            var received = channel.Receive(TimeSpan.FromSeconds(3));

            //Assert
#pragma warning disable CS0618 // The pump uses MT_UNACCEPTABLE to route decoding failures.
            await Assert.That(received.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(received.Body.Value).IsEqualTo(FOREIGN_PAYLOAD);
            await Assert.That(channel.Reject(received, new MessageRejectionReason(RejectionReason.Unacceptable, "foreign schema"))).IsTrue();
        }
        finally
        {
            gateway.CleanUp(producer, channel, []);
        }
    }
}

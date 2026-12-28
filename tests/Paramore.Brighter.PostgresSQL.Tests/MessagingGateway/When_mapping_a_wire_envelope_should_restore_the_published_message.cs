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
using System.Text.Json;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.Postgres;

namespace Paramore.Brighter.PostgresSQL.Tests.MessagingGateway;

public class PostgresWireEnvelopeMappingTests
{
    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, true, false)]
    [Arguments(false, false, true)]
    [Arguments(true, false, true)]
    [Arguments(false, true, true)]
    [Arguments(true, true, true)]
    public async Task When_mapping_a_wire_envelope_should_restore_the_published_message(bool useAsync, bool jsonb, bool largeMessage)
    {
        //Arrange
        var gateway = new PostgresMessageGatewayProvider();
        var topic = gateway.GetOrCreateRoutingKey();
        var publication = gateway.CreatePublication(topic);
        publication.BinaryMessagePayload = jsonb;
        var subscription = new PostgresSubscription(new SubscriptionName(topic.Value), new ChannelName(topic.Value), topic,
            dataType: typeof(Command), messagePumpType: useAsync ? MessagePumpType.Proactor : MessagePumpType.Reactor,
            binaryMessagePayload: jsonb, tableWithLargeMessage: largeMessage);
        var message = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order placed"));
        publication.MapToWire = (source, envelope) => JsonSerializer.Serialize(new { order = source.Id.Value, envelope });
        subscription.MapToWire = publication.MapToWire;
        string? wireId = null;
        subscription.MapFromWire = wire =>
        {
            using var document = JsonDocument.Parse(wire);
            wireId = document.RootElement.GetProperty("order").GetString();
            return document.RootElement.GetProperty("envelope").GetString()!;
        };

        //Act
        Message received;
        if (useAsync)
        {
            var channel = await gateway.CreateChannelAsync(subscription);
            var producer = await gateway.CreateProducerAsync(publication);
            try
            {
                await producer.SendAsync(message);
                received = await channel.ReceiveAsync(TimeSpan.FromSeconds(3));
                await Assert.That(await channel.RequeueAsync(received, TimeSpan.Zero)).IsTrue();
                received = await channel.ReceiveAsync(TimeSpan.FromSeconds(3));
                await channel.AcknowledgeAsync(received);
            }
            finally
            {
                await gateway.CleanUpAsync(producer, channel, [message]);
            }
        }
        else
        {
            var channel = gateway.CreateChannel(subscription);
            var producer = gateway.CreateProducer(publication);
            try
            {
                producer.Send(message);
                received = channel.Receive(TimeSpan.FromSeconds(3));
                await Assert.That(channel.Requeue(received, TimeSpan.Zero)).IsTrue();
                received = channel.Receive(TimeSpan.FromSeconds(3));
                channel.Acknowledge(received);
            }
            finally
            {
                gateway.CleanUp(producer, channel, [message]);
            }
        }

        //Assert
        await Assert.That(wireId).IsEqualTo(message.Id.Value);
        await Assert.That(received.Id).IsEqualTo(message.Id);
        await Assert.That(received.Body.Value).IsEqualTo(message.Body.Value);
    }
}

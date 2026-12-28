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
using System.Text;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using RabbitMQ.Client;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class UnmappableDeliveryRejectionTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_rejecting_an_unmappable_delivery_should_settle_only_after_forwarding_its_original_bytes(bool invalidRouteBound)
    {
        //Arrange
        var queue = $"reject-wire-{Guid.NewGuid():N}";
        var topic = new RoutingKey(queue);
        var invalid = $"{queue}.invalid";
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var writes = 0;
        var subscription = new RmqSubscription(new SubscriptionName(queue), new ChannelName(queue), topic,
            requestType: typeof(Command), messagePumpType: MessagePumpType.Reactor)
        {
            InvalidMessageRoutingKey = new RoutingKey(invalid),
            WireMapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject")),
            MapToWire = (_, wire) =>
            {
                writes++;
                return wire;
            }
        };
        var bytes = Encoding.UTF8.GetBytes("plain text with café");
        var original = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody(bytes));
        var reason = new MessageRejectionReason(RejectionReason.Unacceptable, "Expected JSON");
        var factory = new ChannelFactory(new RmqMessageConsumerFactory(connection));
        var brokerFactory = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        using var broker = brokerFactory.CreateConnection();
        using var admin = broker.CreateModel();
        try
        {
            using (var channel = factory.CreateSyncChannel(subscription))
            {
                using var producer = new RmqMessageProducer(connection);
                producer.Send(original);
                var received = channel.Receive(TimeSpan.FromSeconds(10));
#pragma warning disable CS0618 // An unmappable delivery uses the pump's failure signal.
                await Assert.That(received.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
                await Assert.That(received.Id).IsEqualTo(original.Id);
                if (!invalidRouteBound)
                    admin.QueueUnbind(invalid, connection.Exchange.Name, invalid, null);

                //Act
                if (invalidRouteBound)
                    await Assert.That(channel.Reject(received, reason)).IsTrue();
                else
                    await Assert.That(() => channel.Reject(received, reason)).ThrowsExactly<ChannelFailureException>();
            }

            //Assert
            await Assert.That(writes).IsEqualTo(0);
            await admin.WaitForReadyMessages(invalidRouteBound ? invalid : queue);
            var forwarded = admin.BasicGet(invalid, autoAck: true);
            var remaining = admin.BasicGet(queue, autoAck: true);
            if (invalidRouteBound)
            {
                await Assert.That(remaining).IsNull();
                await Assert.That(forwarded).IsNotNull();
                await Assert.That(forwarded.Body.ToArray()).IsEquivalentTo(bytes, CollectionOrdering.Matching);
                await Assert.That(forwarded.BasicProperties.MessageId).IsEqualTo(original.Id.Value);
                var headers = forwarded.BasicProperties.Headers!;
                await Assert.That(Encoding.UTF8.GetString((byte[])headers[HeaderNames.ORIGINAL_TOPIC]!)).IsEqualTo(topic.Value);
                await Assert.That(Encoding.UTF8.GetString((byte[])headers[HeaderNames.REJECTION_REASON]!)).IsEqualTo("Unacceptable");
                await Assert.That(Encoding.UTF8.GetString((byte[])headers[HeaderNames.REJECTION_MESSAGE]!)).IsEqualTo(reason.Description);
            }
            else
            {
                await Assert.That(forwarded).IsNull();
                await Assert.That(remaining).IsNotNull();
                await Assert.That(remaining.Redelivered).IsTrue();
                await Assert.That(remaining.BasicProperties.MessageId).IsEqualTo(original.Id.Value);
                await Assert.That(remaining.Body.ToArray()).IsEquivalentTo(bytes, CollectionOrdering.Matching);
            }
        }
        finally
        {
            admin.QueueDelete(queue, false, false);
            admin.QueueDelete(invalid, false, false);
        }
    }
}

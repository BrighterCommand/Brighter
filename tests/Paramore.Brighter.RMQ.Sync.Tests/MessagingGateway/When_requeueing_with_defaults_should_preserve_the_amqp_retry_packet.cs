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
using System.Collections.Generic;
using System.Text;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class DefaultAmqpRetryPacketTests
{
    [Test]
    public async Task When_requeueing_with_defaults_should_preserve_the_amqp_retry_packet()
    {
        var queue = $"retry-{Guid.NewGuid():N}";
        var topic = new RoutingKey(queue);
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var subscription = new RmqSubscription(new SubscriptionName(queue), new ChannelName(queue), topic,
            requestType: typeof(Command), messagePumpType: MessagePumpType.Reactor);
        var factory = new ChannelFactory(new RmqMessageConsumerFactory(connection));
        var brokers = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        using var broker = brokers.CreateConnection();
        using var admin = broker.CreateModel();
        try
        {
            using (var channel = factory.CreateSyncChannel(subscription))
            {
                var props = admin.CreateBasicProperties();
                props.MessageId = "order-42";
                props.AppId = "partner";
                props.ContentType = "text/plain";
                props.ContentEncoding = "utf-8";
                props.Priority = 3;
                props.Headers = new Dictionary<string, object>() { ["tenant"] = "north", ["MessageType"] = "MT_EVENT", ["HandledCount"] = 0 };
                admin.BasicPublish(connection.Exchange.Name, topic.Value, false, props, "order placed"u8.ToArray());
                var received = channel.Receive(TimeSpan.FromSeconds(5));
                await Assert.That(received.Id.Value).IsEqualTo("order-42");
                received.Header.UpdateHandledCount();
                await Assert.That(channel.Requeue(received)).IsTrue();
            }
            await admin.WaitForReadyMessages(queue);
            var packet = admin.BasicGet(queue, true);
            await Assert.That(packet).IsNotNull();
            await Assert.That(packet.RoutingKey).IsEqualTo(queue);
            await Assert.That(Encoding.UTF8.GetString(packet.Body.Span)).IsEqualTo("order placed");
            await Assert.That(packet.BasicProperties.AppId).IsEqualTo("partner");
            await Assert.That(packet.BasicProperties.ContentEncoding).IsEqualTo("utf-8");
            await Assert.That(packet.BasicProperties.Priority).IsEqualTo((byte)3);
            var headers = packet.BasicProperties.Headers!;
            await Assert.That(Encoding.UTF8.GetString((byte[])headers["tenant"]!)).IsEqualTo("north");
            await Assert.That(headers["HandledCount"]).IsEqualTo(1);
            await Assert.That(Encoding.UTF8.GetString((byte[])headers["cloudEvents:id"]!)).IsEqualTo("order-42");
        }
        finally
        {
            admin.QueueDelete(queue);
        }
    }
}

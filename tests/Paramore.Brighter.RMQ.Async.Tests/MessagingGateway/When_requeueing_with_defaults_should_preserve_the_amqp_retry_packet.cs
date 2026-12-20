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
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Xunit;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway;

[Trait("Category", "RMQ")]
[Collection("RMQ")]
public class DefaultAmqpRetryPacketTests
{
    [Fact]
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
            requestType: typeof(Command), messagePumpType: MessagePumpType.Proactor);
        var factory = new ChannelFactory(new RmqMessageConsumerFactory(connection));
        var brokers = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        await using var broker = await brokers.CreateConnectionAsync();
        await using var admin = await broker.CreateChannelAsync();
        try
        {
            await using (var channel = await factory.CreateAsyncChannelAsync(subscription))
            {
                var props = new BasicProperties();
                props.MessageId = "order-42";
                props.AppId = "partner";
                props.ContentType = "text/plain";
                props.ContentEncoding = "utf-8";
                props.Priority = 3;
                props.Headers = new Dictionary<string, object?>() { ["tenant"] = "north", ["MessageType"] = "MT_EVENT", ["HandledCount"] = 0 };
                await admin.BasicPublishAsync(connection.Exchange.Name, topic.Value, false, props, "order placed"u8.ToArray());
                var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(5));
                Assert.Equal("order-42", received.Id.Value);
                received.Header.UpdateHandledCount();
                Assert.True(await channel.RequeueAsync(received));
            }
            await admin.WaitForReadyMessagesAsync(queue);
            var packet = await admin.BasicGetAsync(queue, true);
            Assert.NotNull(packet);
            Assert.Equal(queue, packet.RoutingKey);
            Assert.Equal("order placed", Encoding.UTF8.GetString(packet.Body.Span));
            Assert.Equal("partner", packet.BasicProperties.AppId);
            Assert.Equal("utf-8", packet.BasicProperties.ContentEncoding);
            Assert.Equal(3, packet.BasicProperties.Priority);
            var headers = packet.BasicProperties.Headers!;
            Assert.Equal("north", Encoding.UTF8.GetString((byte[])headers["tenant"]!));
            Assert.Equal(1, headers["HandledCount"]);
            Assert.Equal("order-42", Encoding.UTF8.GetString((byte[])headers["cloudEvents:id"]!));
        }
        finally
        {
            await admin.QueueDeleteAsync(queue, false, false);
        }
    }
}

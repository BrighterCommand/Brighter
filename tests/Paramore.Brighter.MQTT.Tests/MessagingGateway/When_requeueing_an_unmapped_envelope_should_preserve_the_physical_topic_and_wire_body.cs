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
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MQTTnet;
using MQTTnet.Client;
using Paramore.Brighter.MessagingGateway.MQTT;
using Paramore.Brighter.MQTT.Tests.MessagingGateway.Helpers.Server;
using Xunit;

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Trait("Category", "MQTT")]
public class MqttDefaultRetryPacketTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_requeueing_an_unmapped_envelope_should_preserve_the_physical_topic_and_wire_body(bool asynchronous)
    {
        const string prefix = "partners/orders";
        //Arrange
        using var server = MqttTestServer.CreateTestMqttServer(new MqttFactory())!;
        var observed = new ConcurrentQueue<(string Topic, string Payload)>();
        server.MqttServer.InterceptingPublishAsync += args =>
        {
            var packet = args.ApplicationMessage;
            observed.Enqueue((packet.Topic, Encoding.UTF8.GetString(packet.PayloadSegment)));
            return Task.CompletedTask;
        };
        var config = new MqttMessagingGatewayConsumerConfiguration
        {
            Hostname = "127.0.0.1", Port = server.ServerPort, TopicPrefix = prefix, ClientID = "receiver"
        };
        var subscription = new MqttSubscription<Command>();
        await using var consumer = (MqttMessageConsumer)new MqttMessageConsumerFactory(config).CreateAsync(subscription);
        using var sender = new MqttFactory().CreateMqttClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await sender.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(config.Hostname, config.Port).Build(), timeout.Token);
        var ingress = prefix + "/ingress";
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("billing"), MessageType.MT_EVENT),
            new MessageBody("invoice"));
        var original = MqttMessagePublisher.CreateMqttMessage(message, prefix);
        original.Topic = ingress;
        await sender.PublishAsync(original, timeout.Token);
        var received = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token));
        Assert.Equal("billing", received.Header.Topic.Value);

        //Act
        var accepted = asynchronous
            ? await consumer.RequeueAsync(received, TimeSpan.Zero, timeout.Token)
            : consumer.Requeue(received, TimeSpan.Zero);
        var retry = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token));

        //Assert
        Assert.True(accepted);
        Assert.Collection(observed,
            first => Assert.Equal(ingress, first.Topic),
            second =>
            {
                Assert.Equal(ingress, second.Topic);
                using var payload = JsonDocument.Parse(second.Payload);
                Assert.Equal("billing", payload.RootElement.GetProperty("header").GetProperty("topic").GetString());
                Assert.Equal("invoice", payload.RootElement.GetProperty("body").GetProperty("value").GetString());
            });
        Assert.Equal("billing", retry.Header.Topic.Value);
    }
}

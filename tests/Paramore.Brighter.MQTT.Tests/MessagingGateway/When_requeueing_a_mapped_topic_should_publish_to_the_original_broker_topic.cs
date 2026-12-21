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

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Property("Category", "MQTT")]
public class MqttRetryTopicTests
{
    [Test]
    [Arguments(false, "orders", false)]
    [Arguments(true, "orders", false)]
    [Arguments(false, "partners/orders", true)]
    [Arguments(true, "partners/orders", true)]
    public async Task When_requeueing_a_mapped_topic_should_publish_to_the_original_broker_topic(
        bool asynchronous, string prefix, bool replacePacket)
    {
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
        var subscription = new MqttSubscription<Command>
        {
            WireMapping = new WireMessageMapping().Map(WireField.Topic, WireTarget.Body("logicalTopic"))
        };
        if (replacePacket)
        {
            subscription.MapFromWire = packet =>
            {
                packet.Topic = "reader/normalized";
                return new Message(new MessageHeader(Id.Random(), new RoutingKey(packet.Topic), MessageType.MT_EVENT),
                    new MessageBody(packet.PayloadSegment.ToArray()));
            };
            subscription.MapToWire = (_, packet) => new MqttApplicationMessageBuilder()
                .WithTopic(prefix + "/writer").WithPayload(packet.PayloadSegment).Build();
        }

        await using var consumer = (MqttMessageConsumer)new MqttMessageConsumerFactory(config).CreateAsync(subscription);
        using var sender = new MqttFactory().CreateMqttClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await sender.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(config.Hostname, config.Port).Build(), timeout.Token);
        var ingress = prefix + "/ingress";
        var original = new MqttApplicationMessageBuilder().WithTopic(ingress).WithPayload("""{"logicalTopic":"billing"}""").Build();
        await sender.PublishAsync(original, timeout.Token);
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();
        await Assert.That(received.Header.Topic.Value).IsEqualTo("billing");

        //Act
        var accepted = asynchronous
            ? await consumer.RequeueAsync(received, TimeSpan.Zero, timeout.Token)
            : consumer.Requeue(received, TimeSpan.Zero);
        var retry = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

        //Assert
        await Assert.That(accepted).IsTrue();
        await Assert.That(observed).Count().IsEqualTo(2);
        await Assert.That(observed.ElementAt(0).Topic).IsEqualTo(ingress);
        await Assert.That(observed.ElementAt(1).Topic).IsEqualTo(ingress);
        using var payload = JsonDocument.Parse(observed.ElementAt(1).Payload);
        await Assert.That(payload.RootElement.GetProperty("logicalTopic").GetString()).IsEqualTo("billing");
        await Assert.That(retry.Header.Topic.Value).IsEqualTo("billing");
    }
}

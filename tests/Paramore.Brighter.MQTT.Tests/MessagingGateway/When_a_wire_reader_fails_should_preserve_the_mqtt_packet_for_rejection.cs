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
using MQTTnet;
using MQTTnet.Client;
using Paramore.Brighter.MessagingGateway.MQTT;
using Paramore.Brighter.MQTT.Tests.MessagingGateway.Helpers.Server;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Property("Category", "MQTT")]
public class MqttWireReaderFailureTests
{
    [Test]
    public async Task When_a_wire_reader_fails_should_preserve_the_mqtt_packet_for_rejection()
    {
        //Arrange
        using var server = MqttTestServer.CreateTestMqttServer(new MqttFactory())!;
        var config = new MqttMessagingGatewayConsumerConfiguration
        {
            Hostname = "127.0.0.1", Port = server.ServerPort, TopicPrefix = "orders", ClientID = "buyer"
        };
        var subscription = new MqttSubscription<Command>
        {
            MapFromWire = packet =>
            {
                packet.Topic = "changed";
                packet.PayloadSegment.AsSpan()[0] = 0;
                throw new FormatException("Unrecognized order format.");
            }
        };
        await using var consumer = new MqttMessageConsumerFactory(config).CreateAsync(subscription);
        using var publisher = new MqttFactory().CreateMqttClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(config.Hostname, config.Port).Build(), timeout.Token);
        var bytes = new byte[] { 255, 0, 1 };
        var wire = new MqttApplicationMessageBuilder().WithTopic("orders/placed").WithPayload(bytes).Build();

        //Act
        await publisher.PublishAsync(wire, timeout.Token);
        var rejected = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(2), timeout.Token)).HasSingleItem();

        //Assert
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
        await Assert.That(rejected.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
        await Assert.That(rejected.Header.Topic.Value).IsEqualTo("orders/placed");
        await Assert.That(rejected.Body.Memory.ToArray()).IsEquivalentTo(bytes, CollectionOrdering.Matching);
    }
}

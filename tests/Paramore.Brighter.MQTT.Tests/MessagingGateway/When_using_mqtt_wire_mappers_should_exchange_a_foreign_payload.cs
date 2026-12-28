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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MQTTnet;
using Paramore.Brighter.MessagingGateway.MQTT;
using Paramore.Brighter.MQTT.Tests.MessagingGateway.Helpers.Server;

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Property("Category", "MQTT")]
public class MqttWireMappingTests
{
    [Test]
    public async Task When_using_mqtt_wire_mappers_should_exchange_a_foreign_payload()
    {
        //Arrange
        using var server = MqttTestServer.CreateTestMqttServer(new MqttFactory())!;
        var config = new MqttMessagingGatewayConsumerConfiguration
        {
            Hostname = "127.0.0.1", Port = server.ServerPort, TopicPrefix = "orders", ClientID = "buyer"
        };
        var subscription = new MqttSubscription<Command>
        {
            MapFromWire = packet => new Message(
                new MessageHeader(Id.Random(), new RoutingKey(packet.Topic.Split('/')[1]), MessageType.MT_EVENT),
                new MessageBody(Encoding.UTF8.GetString(packet.PayloadSegment))),
            MapToWire = (message, packet) => new MqttApplicationMessageBuilder()
                .WithTopic(packet.Topic).WithPayload("retry:" + message.Body.Value).Build()
        };
        await using var consumer = new MqttMessageConsumerFactory(config).CreateAsync(subscription);
        var publication = new MqttPublication
        {
            MapToWire = (message, packet) => new MqttApplicationMessageBuilder()
                .WithTopic(packet.Topic).WithPayload("external:" + message.Body.Value).Build()
        };
        await using var producer = new MqttMessageProducer(
            new MqttMessagePublisher(new MqttMessagingGatewayProducerConfiguration
            {
                Hostname = config.Hostname, Port = config.Port, TopicPrefix = config.TopicPrefix
            }), publication);
        var order = new Message(new MessageHeader(Id.Random(), new RoutingKey("placed"), MessageType.MT_EVENT),
            new MessageBody("order-42"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        //Act
        await producer.SendAsync(order, timeout.Token);
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

        await Assert.That(await consumer.RequeueAsync(received, TimeSpan.Zero, timeout.Token)).IsTrue();
        var redelivery = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token)).HasSingleItem();

        //Assert
        await Assert.That(received.Body.Value).IsEqualTo("external:order-42");
        await Assert.That(received.Header.Topic.Value).IsEqualTo("placed");
        await Assert.That(redelivery.Body.Value).IsEqualTo("retry:external:order-42");
    }
}

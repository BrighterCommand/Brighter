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
public class DefaultMqttWireFormatTests
{
    [Test]
    public async Task When_publishing_with_defaults_should_preserve_the_mqtt_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7"), new MessageBody("order placed"));
        var packet = MqttMessagePublisher.CreateMqttMessage(message, "partners");

        await Assert.That(packet.Topic).IsEqualTo("partners/orders");
        await Assert.That(packet.QualityOfServiceLevel).IsEqualTo(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
        using var json = JsonDocument.Parse(packet.PayloadSegment.AsMemory());
        await Assert.That(json.RootElement.GetProperty("header").GetProperty("messageId").GetString()).IsEqualTo("order-42");
        await Assert.That(json.RootElement.GetProperty("header").GetProperty("correlationId").GetString()).IsEqualTo("batch-7");
        await Assert.That(json.RootElement.GetProperty("body").GetProperty("value").GetString()).IsEqualTo("order placed");
    }
}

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
public class DefaultMqttWireFormatTests
{
    [Fact]
    public void When_publishing_with_defaults_should_preserve_the_mqtt_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7"), new MessageBody("order placed"));
        var packet = MqttMessagePublisher.CreateMqttMessage(message, "partners");

        Assert.Equal("partners/orders", packet.Topic);
        Assert.Equal(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, packet.QualityOfServiceLevel);
        using var json = JsonDocument.Parse(packet.PayloadSegment.AsMemory());
        Assert.Equal("order-42", json.RootElement.GetProperty("header").GetProperty("messageId").GetString());
        Assert.Equal("batch-7", json.RootElement.GetProperty("header").GetProperty("correlationId").GetString());
        Assert.Equal("order placed", json.RootElement.GetProperty("body").GetProperty("value").GetString());
    }
}

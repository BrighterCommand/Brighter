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
using MQTTnet;

namespace Paramore.Brighter.MessagingGateway.MQTT;

/// <summary>Configures an MQTT publication that customizes its application packets.</summary>
public class MqttPublication : Publication
{
    /// <inheritdoc />
    public override WireMessageMapping? WireMapping
    {
        get => base.WireMapping;
        set => base.WireMapping = JsonWireMessage.Validate(value);
    }

    internal Func<Message, string?>? GetDeliveryTopic { get; init; }

    /// <summary>Maps the outgoing message and the default MQTT packet to the packet to publish.</summary>
    /// <value>A delegate returning the <see cref="MqttApplicationMessage"/> to send, or <see langword="null"/> to use the gateway's encoder.</value>
    public Func<Message, MqttApplicationMessage, MqttApplicationMessage>? MapToWire { get; set; }
}

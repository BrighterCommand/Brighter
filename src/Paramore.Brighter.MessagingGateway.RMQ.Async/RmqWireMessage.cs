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
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

/// <summary>The AMQP content properties and body carried by a delivery.</summary>
/// <param name="Properties">The AMQP properties, including application headers.</param>
/// <param name="Body">The message payload.</param>
public readonly record struct RmqWireMessage(BasicProperties Properties, ReadOnlyMemory<byte> Body)
{
    internal static void ValidateWireMapping(WireMessageMapping? mapping)
    {
        if (mapping == null) return;
        mapping.ValidateAttributes((field, key) =>
        {
            ValidateWireKey(key);
            ValidateRequiredTarget(field, key);
            if (mapping.MapsBag(key))
                throw new ConfigurationException($"The bag and attribute targets share the same wire header '{key}'.");
        });
        mapping.ValidateBagKeys(ValidateWireKey);
        mapping.ValidateBagTargets(ValidateRequiredTarget);
    }

    private static void ValidateRequiredTarget(WireField field, string key)
    {
        var required = RequiredField(key);
        if (key == HeaderNames.HANDLED_COUNT || (required != null && required != field))
            throw new ConfigurationException($"The wire header '{key}' is required by the gateway.");
    }

    internal static WireField? RequiredField(string key) => key switch
    {
        HeaderNames.MESSAGE_TYPE => WireField.MessageType,
        HeaderNames.TOPIC => WireField.Topic,
        HeaderNames.CLOUD_EVENTS_ID => WireField.MessageId,
        HeaderNames.CLOUD_EVENTS_TYPE => WireField.Type,
        HeaderNames.CLOUD_EVENTS_SOURCE => WireField.Source,
        HeaderNames.CLOUD_EVENTS_SPEC_VERSION => WireField.SpecVersion,
        HeaderNames.CLOUD_EVENTS_TIME => WireField.TimeStamp,
        _ => null
    };

    private static void ValidateWireKey(string key)
    {
        if (RmqRetry.IsTransportHeader(key) || MessageHeader.IsLocalHeader(key) || key is HeaderNames.DELIVERY_TAG or Message.RedeliveredHeaderName
            or HeaderNames.DELAY_MILLISECONDS or HeaderNames.ORIGINAL_MESSAGE_ID)
            throw new ConfigurationException($"'{key}' is reserved for RabbitMQ delivery.");
    }
}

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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RabbitMQ.Client;

#if RMQ_SYNC
using WireProperties = RabbitMQ.Client.IBasicProperties;
namespace Paramore.Brighter.MessagingGateway.RMQ.Sync;
#else
using WireProperties = RabbitMQ.Client.BasicProperties;
namespace Paramore.Brighter.MessagingGateway.RMQ.Async;
#endif

/// <summary>The AMQP content properties and body carried by a delivery.</summary>
/// <param name="Properties">The AMQP properties, including application headers.</param>
/// <param name="Body">The message payload.</param>
public readonly record struct RmqWireMessage(WireProperties Properties, ReadOnlyMemory<byte> Body)
{
    internal static void ValidateWireMapping(WireMessageMapping? mapping)
    {
        mapping?.Gateway.ValidateHeaders("RabbitMQ", IsDeliveryKey, RequiredTarget);
    }

#if RMQ_SYNC
    internal static RmqWireMessage CopyDelivery(IBasicProperties source, ReadOnlyMemory<byte> body, IBasicProperties copy)
    {
        if (source.IsAppIdPresent()) copy.AppId = source.AppId;
        if (source.IsClusterIdPresent()) copy.ClusterId = source.ClusterId;
        if (source.IsContentEncodingPresent()) copy.ContentEncoding = source.ContentEncoding;
        if (source.IsContentTypePresent()) copy.ContentType = source.ContentType;
        if (source.IsCorrelationIdPresent()) copy.CorrelationId = source.CorrelationId;
        if (source.IsDeliveryModePresent()) copy.DeliveryMode = source.DeliveryMode;
        if (source.IsExpirationPresent()) copy.Expiration = source.Expiration;
        if (source.IsMessageIdPresent()) copy.MessageId = source.MessageId;
        if (source.IsPriorityPresent()) copy.Priority = source.Priority;
        if (source.IsReplyToPresent()) copy.ReplyTo = source.ReplyTo;
        if (source.IsTimestampPresent()) copy.Timestamp = source.Timestamp;
        if (source.IsTypePresent()) copy.Type = source.Type;
        if (source.IsUserIdPresent()) copy.UserId = source.UserId;
#else
    internal static RmqWireMessage CopyDelivery(IReadOnlyBasicProperties source, ReadOnlyMemory<byte> body)
    {
        var copy = new BasicProperties(source);
#endif
        if (source.Headers != null)
            copy.Headers = source.Headers.ToDictionary(pair => pair.Key, pair => CopyValue(pair.Value));
        return new RmqWireMessage(copy, body.ToArray());
    }

    private static object? CopyValue(object? value) => value switch
    {
        byte[] bytes => bytes.ToArray(),
        IDictionary<string, object?> table => table.ToDictionary(pair => pair.Key, pair => CopyValue(pair.Value)),
        IList list => list.Cast<object?>().Select(CopyValue).ToList(),
        _ => value
    };

    private static WireField? RequiredTarget(string key) => key == HeaderNames.HANDLED_COUNT
        ? throw new ConfigurationException($"The wire header '{key}' is required by the gateway.")
        : RequiredField(key);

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

    private static bool IsDeliveryKey(string key) =>
        RmqRetry.IsTransportHeader(key) || key is HeaderNames.DELIVERY_TAG or Message.RedeliveredHeaderName
            or HeaderNames.DELAY_MILLISECONDS or HeaderNames.ORIGINAL_MESSAGE_ID;
}

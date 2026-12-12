#region Licence

/* The MIT License (MIT)
Copyright © 2014 Bob Gregory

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
using System.Linq;
using System.Globalization;
using System.Net.Mime;
using System.Text;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

internal sealed partial class RmqMessageCreator
{
    private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<RmqMessageCreator>();

    public static Message CreateMessage(BasicDeliverEventArgs fromQueue, Func<RmqWireMessage, RmqWireMessage>? mapFromWire = null,
        WireMessageMapping? wireMapping = null)
    {
        var topic = HeaderResult<RoutingKey>.Empty();
        var messageId = HeaderResult<Id>.Empty();

        var delivery = fromQueue;
        var originalId = delivery.BasicProperties.MessageId;
        Message message;
        try
        {
            if (mapFromWire != null)
                fromQueue = NormalizeDelivery(fromQueue, mapFromWire);

            var basicProperties = fromQueue.BasicProperties;
            var headers = basicProperties.Headers ?? new Dictionary<string, object?>();
            topic = ReadTopic(fromQueue, headers);
            messageId = ReadMessageId(basicProperties.MessageId, headers);

            var messageHeader = CreateMessageHeader(fromQueue, headers, topic, messageId);
            var properties = new RmqWireProperties(basicProperties.Type, basicProperties.ContentType,
                basicProperties.CorrelationId, basicProperties.ContentEncoding, basicProperties.AppId,
                basicProperties.IsPriorityPresent() ? basicProperties.Priority : null);
            message = new Message(messageHeader, new MessageBody(fromQueue.Body, properties.BodyContentType()));

            ProcessHeaderBag(headers, message);
            if (wireMapping != null)
                message = wireMapping.Read(message, key => headers.TryGetValue(key, out var value) && value != null
                    ? Convert.ToString(RmqWireProperties.ReadHeaderValue(value), CultureInfo.InvariantCulture) : null);
            RmqRetry.RecordWireProperties(message, properties);
            if (!messageId.Success)
                RmqRetry.MarkGeneratedId(message);
        }
        catch (Exception e)
        {
            Log.FailedToCreateMessageFromAmqpMessage(s_logger, e);
            if (mapFromWire == null && wireMapping == null)
                message = Message.FailureMessage(topic.Result, messageId.Result);
            else
            {
                var headers = delivery.BasicProperties.Headers ?? new Dictionary<string, object?>();
                var id = ReadMessageId(originalId, headers);
                var failure = MessageHeader.FailureMessageHeader(new RoutingKey(delivery.RoutingKey), id.Result);
                message = new Message(failure, new MessageBody(delivery.Body));
            }
        }

        SetMessageMetadata(delivery, message);
        return message;
    }

    private static BasicDeliverEventArgs NormalizeDelivery(BasicDeliverEventArgs delivery,
        Func<RmqWireMessage, RmqWireMessage> normalize)
    {
        var wire = normalize(new RmqWireMessage(new BasicProperties(delivery.BasicProperties), delivery.Body));
        return new BasicDeliverEventArgs(delivery.ConsumerTag, delivery.DeliveryTag, delivery.Redelivered,
            delivery.Exchange, delivery.RoutingKey, wire.Properties, wire.Body, delivery.CancellationToken);
    }

    private static MessageHeader CreateMessageHeader(BasicDeliverEventArgs fromQueue, IDictionary<string, object?> headers,
        HeaderResult<RoutingKey?> topic, HeaderResult<Id?> messageId)
    {
        var properties = fromQueue.BasicProperties;
        var timeStamp = RmqWireProperties.ReadEventTime(headers, HeaderNames.CLOUD_EVENTS_TIME,
            properties.IsTimestampPresent() ? properties.Timestamp.UnixTime : null);
        var handledCount = ReadHandledCount(headers);
        var messageType = ReadMessageType(headers);
        var replyTo = ReadReplyTo(fromQueue.BasicProperties);
        var correlationId = ReadCorrelationId(headers, fromQueue.BasicProperties.CorrelationId);
        var source = RmqWireProperties.ReadEventSource(headers, RmqWireProperties.DefaultSource);
        var type = ReadType(headers);
        var dataSchema = ReadDataSchema(headers);
        var traceParent = ReadTraceParent(headers);
        var traceState = ReadTraceState(headers);
        var subject = ReadSubject(headers);

        var baggage = new Baggage();
        var baggageHeader = ReadBaggage(headers);
        if (baggageHeader.Success)
            baggage.LoadBaggage(baggageHeader.Result);

        if (false == (messageType.Success && handledCount.Success))
            throw new InvalidOperationException("Required message header values are missing");
        
        var contentType = new ContentType(fromQueue.BasicProperties.ContentType ?? MediaTypeNames.Text.Plain); 

        return new MessageHeader(
            messageId: messageId.Result ?? string.Empty,
            topic: topic.Result ?? RoutingKey.Empty,
            messageType.Result,
            source: source,
            type: type.Result,
            timeStamp: timeStamp,
            correlationId: correlationId.Result,
            replyTo: new RoutingKey(replyTo.Result?.Value ?? string.Empty),
            contentType: contentType,
            handledCount: handledCount.Result,
            dataSchema: dataSchema.Result,
            subject: subject.Result,
            delayed: TimeSpan.Zero,
            traceParent: traceParent.Result,
            traceState: traceState.Result,
            baggage: baggage
        );
    }

    private static void ProcessHeaderBag(IDictionary<string, object?> headers, Message message)
    {
        foreach (var header in headers)
        {
            if (!RmqRetry.IsTransportHeader(header.Key) && !MessageHeader.IsLocalHeader(header.Key))
                message.Header.Bag.Add(header.Key, RmqWireProperties.ReadHeaderValue(header.Value)!);
        }
    }

    private static void SetMessageMetadata(BasicDeliverEventArgs fromQueue, Message message)
    {
        var deliveryTag = ReadDeliveryTag(fromQueue.DeliveryTag);
        var redelivered = ReadRedeliveredFlag(fromQueue.Redelivered);

        message.DeliveryTag = deliveryTag.Result;
        message.Redelivered = redelivered.Result;
        message.Persist = fromQueue.BasicProperties.DeliveryMode == DeliveryModes.Persistent;
    }

    private static HeaderResult<string?> ReadHeader(IDictionary<string, object?> dict, string key, bool dieOnMissing = false)
    {
        if (false == dict.TryGetValue(key, out object? value))
        {
            return new HeaderResult<string?>(string.Empty, !dieOnMissing);
        }

        if (!(value is byte[] bytes))
        {
            Log.HeaderValueCouldNotBeCastToByteArray(s_logger, key);
            return new HeaderResult<string?>(null, false);
        }

        try
        {
            var val = Encoding.UTF8.GetString(bytes);
            return new HeaderResult<string?>(val, true);
        }
        catch (Exception e)
        {
            var firstTwentyBytes = BitConverter.ToString(bytes.Take(20).ToArray());
            Log.FailedToReadHeaderValueAsUtf8(s_logger, key, firstTwentyBytes, e);
            return new HeaderResult<string?>(null, false);
        }
    }

    private static HeaderResult<Id?> ReadCorrelationId(IDictionary<string, object?> headers, string? amqpCorrelationId)
    {
        if (headers.TryGetValue(HeaderNames.CORRELATION_ID, out var correlationHeader) && correlationHeader is byte[] { Length: > 0 } bytes)
        {
            var correlationId = Encoding.UTF8.GetString(bytes);
            return new HeaderResult<Id?>(new Id(correlationId), true);
        }

        return string.IsNullOrEmpty(amqpCorrelationId)
            ? new HeaderResult<Id?>(null, false)
            : new HeaderResult<Id?>(new Id(amqpCorrelationId!), true);
    }

    private static HeaderResult<ulong> ReadDeliveryTag(ulong deliveryTag)
    {
        return new HeaderResult<ulong>(deliveryTag, true);
    }

    private static HeaderResult<MessageType> ReadMessageType(IDictionary<string, object?> headers)
    {
        return ReadHeader(headers, HeaderNames.MESSAGE_TYPE)
            .Map(s =>
            {
                if (string.IsNullOrEmpty(s))
                {
                    return new HeaderResult<MessageType>(MessageType.MT_EVENT, true);
                }

                var success = Enum.TryParse(s, true, out MessageType result);
                return new HeaderResult<MessageType>(result, success);
            });
    }

    private static HeaderResult<int> ReadHandledCount(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.HANDLED_COUNT, out object? header) == false)
        {
            return new HeaderResult<int>(0, true);
        }

        switch (header)
        {
            case byte[] value:
            {
                var val = int.TryParse(Encoding.UTF8.GetString(value), out var handledCount) ? handledCount : 0;
                return new HeaderResult<int>(val, true);
            }
            case int value:
                return new HeaderResult<int>(value, true);
            default:
                return new HeaderResult<int>(0, true);
        }
    }

    private static HeaderResult<RoutingKey?> ReadTopic(BasicDeliverEventArgs fromQueue, IDictionary<string, object?> headers)
    {
        var res = ReadHeader(headers, HeaderNames.TOPIC).Map(s =>
        {
            var val = string.IsNullOrEmpty(s) ? new RoutingKey(fromQueue.RoutingKey) : new RoutingKey(s ?? string.Empty);
            return new HeaderResult<RoutingKey?>(val, true);
        });

        if (res.Success)
        {
            return res;
        }
        
        return new HeaderResult<RoutingKey?>(new RoutingKey(fromQueue.RoutingKey), true);
    }

    private static HeaderResult<Id?> ReadMessageId(string? messageId, IDictionary<string, object?> headers)
    {
        if (string.IsNullOrEmpty(messageId))
            messageId = ReadHeader(headers, "cloudEvents_id").Result;
        if (string.IsNullOrEmpty(messageId))
            messageId = ReadHeader(headers, "cloudEvents:id").Result;

        if (string.IsNullOrEmpty(messageId))
        {
            var newMessageId = Id.Random();
            Log.NoMessageIdFoundInMessage(s_logger, newMessageId.Value);
            return new HeaderResult<Id?>(newMessageId, false);
        }

        return new HeaderResult<Id?>(Id.Create(messageId), true);
    }

    private static HeaderResult<bool> ReadRedeliveredFlag(bool redelivered)
    {
        return new HeaderResult<bool>(redelivered, true);
    }

    private static HeaderResult<RoutingKey?> ReadReplyTo(IReadOnlyBasicProperties basicProperties)
    {
        if (basicProperties.IsReplyToPresent())
        {
            return new HeaderResult<RoutingKey?>(new RoutingKey(basicProperties.ReplyTo!), true);
        }

        return new HeaderResult<RoutingKey?>(null, true);
    }

    private static HeaderResult<CloudEventsType> ReadType(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_TYPE, out var type)
            && type is byte[] typeArray)
        {
            return new HeaderResult<CloudEventsType>(new CloudEventsType(Encoding.UTF8.GetString(typeArray)), true);
        }

        return new HeaderResult<CloudEventsType>(CloudEventsType.Empty, true);
    }

    private static HeaderResult<string?> ReadSubject(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_SUBJECT, out var subject)
            && subject is byte[] subjectArray)
        {
            return new HeaderResult<string?>(Encoding.UTF8.GetString(subjectArray), true);
        }

        return new HeaderResult<string?>(null, true);
    }

    private static HeaderResult<Uri?> ReadDataSchema(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_DATA_SCHEMA, out var dataSchema)
            && dataSchema is byte[] dataSchemaArray
            && Uri.TryCreate(Encoding.UTF8.GetString(dataSchemaArray), UriKind.RelativeOrAbsolute, out var uri))
        {
            return new HeaderResult<Uri?>(uri, true);
        }

        return new HeaderResult<Uri?>(null, true);
    }

    private static HeaderResult<TraceParent?> ReadTraceParent(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_TRACE_PARENT, out var traceParent)
            && traceParent is byte[] traceParentArray)
        {
            return new HeaderResult<TraceParent?>(Encoding.UTF8.GetString(traceParentArray), true);
        }

        return new HeaderResult<TraceParent?>(string.Empty, true);
    }

    private static HeaderResult<TraceState?> ReadTraceState(IDictionary<string, object?> headers)
    {
        object? traceState = null;
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_TRACE_STATE, out traceState)
            && traceState is byte[] traceParentArray)
        {
            return new HeaderResult<TraceState?>(Encoding.UTF8.GetString(traceParentArray), true);
        }
        
#pragma warning disable CS0618 // Type or member is obsolete
        if (headers.TryGetValue(HeaderNames.CLOUD_EVENTS_TRACE_STATE_DEPRECATED, out traceState)
#pragma warning restore CS0618 // Type or member is obsolete
            && traceState is byte[] traceParentDeprecatedArray)
        {
            return new HeaderResult<TraceState?>(Encoding.UTF8.GetString(traceParentDeprecatedArray), true);
        }

        return new HeaderResult<TraceState?>(string.Empty, true);
    }

    private static HeaderResult<string?> ReadBaggage(IDictionary<string, object?> headers)
    {
        if (headers.TryGetValue(HeaderNames.W3C_BAGGAGE, out var traceParent)
            && traceParent is byte[] traceParentArray)
        {
            return new HeaderResult<string?>(Encoding.UTF8.GetString(traceParentArray), true);
        }

        return new HeaderResult<string?>(string.Empty, true);
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Failed to create message from amqp message")]
        public static partial void FailedToCreateMessageFromAmqpMessage(ILogger logger, Exception e);

        [LoggerMessage(LogLevel.Warning, "The value of header {Key} could not be cast to a byte array")]
        public static partial void HeaderValueCouldNotBeCastToByteArray(ILogger logger, string key);

        [LoggerMessage(LogLevel.Warning, "Failed to read the value of header {Key} as UTF-8, first 20 byes follow: \n\t{FirstTwentyBytes}")]
        public static partial void FailedToReadHeaderValueAsUtf8(ILogger logger, string key, string firstTwentyBytes, Exception e);

        [LoggerMessage(LogLevel.Debug, "No message id found in message MessageId, new message id is {Id}")]
        public static partial void NoMessageIdFoundInMessage(ILogger logger, string id);
    }
}

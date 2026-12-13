using System.Net.Mime;
using Google.Cloud.PubSub.V1;
using Google.Protobuf;
using Google.Protobuf.Collections;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.MessagingGateway.GcpPubSub;

internal static partial class Parser
{
    private static readonly ILogger s_logger = ApplicationLogging.CreateLogger(typeof(Parser));

    [LoggerMessage(LogLevel.Warning, "Could not map Pub/Sub message {MessageId}")]
    private static partial void WireMappingFailed(ILogger logger, Exception exception, string messageId);

    private static readonly HashSet<string> s_ignoreHeaders = new(StringComparer.InvariantCultureIgnoreCase)
    {
        HeaderNames.MessageType,
        HeaderNames.CorrelationId,
        HeaderNames.Topic,
        HeaderNames.HandledCount,
        HeaderNames.Id,
        HeaderNames.ContentType,
        HeaderNames.Timestamp,
        HeaderNames.ReplyTo,
        HeaderNames.Subject,
        HeaderNames.SpecVersion,
        HeaderNames.Type,
        HeaderNames.Source,
        HeaderNames.DataSchema,
        HeaderNames.TraceParent,
        HeaderNames.TraceState,
        HeaderNames.Baggage,
        HeaderNames.PartitionKey,
        "googclient_deliveryattempt"
    };


    public static Message ToBrighterMessage(GcpStreamMessage received, Func<PubsubMessage, PubsubMessage>? mapFromWire, WireMessageMapping? wireMapping)
        => ToBrighterMessage(received.Message, received, PubsubExtensions.GetDeliveryAttempt(received.Message), mapFromWire, wireMapping);

    public static Message ToBrighterMessage(ReceivedMessage received, Func<PubsubMessage, PubsubMessage>? mapFromWire, WireMessageMapping? wireMapping)
        => ToBrighterMessage(received.Message, received.AckId, received.DeliveryAttempt, mapFromWire, wireMapping);

    private static Message ToBrighterMessage(PubsubMessage message, object receipt, int? deliveryAttempt,
        Func<PubsubMessage, PubsubMessage>? mapFromWire, WireMessageMapping? wireMapping)
    {
        Message result;
        if (mapFromWire == null && wireMapping == null)
        {
            result = ReadMessage(message);
        }
        else
        {
            try
            {
                var mapped = mapFromWire == null ? message : mapFromWire(message.Clone())
                    ?? throw new InvalidOperationException("MapFromWire must return a Pub/Sub message.");
                result = ReadMessage(mapped);
                if (wireMapping != null)
                {
                    wireMapping.Gateway.ForEachBagTarget((_, key) =>
                    {
                        if (mapped.Attributes.TryGetValue(key, out var value))
                            result.Header.Bag[key] = value;
                    });
                    result = wireMapping.Read(result, key => mapped.Attributes.TryGetValue(key, out var value) ? value : null);
                }
            }
            catch (Exception exception)
            {
                var id = message.Attributes.TryGetValue(HeaderNames.Id, out var originalId) ? originalId : message.MessageId;
                WireMappingFailed(s_logger, exception, id);
                result = Message.FailureMessage(ReadTopic(message.Attributes), id);
                result.Body = new MessageBody(message.Data.ToByteArray());
                result.Header.HandledCount = ReadHandleCount(message.Attributes);
            }
        }

        result.Header.Bag["ReceiptHandle"] = receipt;
        result.Header.HandledCount = DeliveryCount.Resolve(result.Header.HandledCount, deliveryAttempt, result.Header.Bag);
        return result;
    }

    private static Message ReadMessage(PubsubMessage message)
    {
        var partitionKey = ReadPartitionKey(message);
        var topic = ReadTopic(message.Attributes);
        var messageId = ReadMessageId(message.Attributes);
        var handleCount = ReadHandleCount(message.Attributes);
        var contentType = ReadContentType(message.Attributes);
        var messageType = ReadMessageType(message.Attributes);
        var timestamp = ReadTimestamp(message.Attributes);
        var replyTo = ReadReplyTo(message.Attributes);
        var correlationId = ReadCorrelationId(message.Attributes);
        var subject = ReadSubject(message.Attributes);
        var type = ReadType(message.Attributes);
        var source = ReadSource(message.Attributes);
        var dataSchema = ReadDataSchema(message.Attributes);
        var traceParent = ReadTraceParent(message.Attributes);
        var traceState = ReadTraceState(message.Attributes);
        var baggage = ReadBaggage(message.Attributes);

        var messageHeader = new MessageHeader(
            messageId: messageId,
            topic: topic,
            messageType: messageType,
            source: source,
            type: type,
            timeStamp: timestamp,
            correlationId: correlationId,
            replyTo: replyTo,
            contentType: contentType,
            handledCount: handleCount,
            dataSchema: dataSchema,
            subject: subject,
            delayed: TimeSpan.Zero,
            partitionKey: partitionKey,
            baggage: baggage,
            traceParent: traceParent,
            traceState: traceState
        );

        foreach (var header in message.Attributes
                     .Where(x => !s_ignoreHeaders.Contains(x.Key)))
        {
            messageHeader.Bag[header.Key] = header.Value;
        }

        return new Message(messageHeader, new MessageBody(message.Data.ToByteArray()));
    }

    private static string ReadPartitionKey(PubsubMessage message)
    {
        // A message from a producer that predates the partition key attribute carries its key only as the ordering key
        if (message.Attributes.TryGetValue(HeaderNames.PartitionKey, out var partitionKey))
        {
            return partitionKey;
        }

        return message.OrderingKey;
    }

    private static RoutingKey ReadTopic(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Topic, out var topic))
        {
            return new RoutingKey(topic);
        }

        return RoutingKey.Empty;
    }

    private static string ReadMessageId(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Id, out var id))
        {
            return id;
        }

        return Guid.NewGuid().ToString();
    }

    private static ContentType ReadContentType(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.ContentType, out var contentType))
        {
            return new ContentType(contentType);
        }

        return new ContentType("text/plain");
    }

    private static int ReadHandleCount(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.HandledCount, out var val) && int.TryParse(val, out var handleCount))
        {
            return handleCount;
        }

        return 0;
    }

    private static MessageType ReadMessageType(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.MessageType, out var val) &&
            Enum.TryParse<MessageType>(val, out var messageType))
        {
            return messageType;
        }

        return MessageType.MT_EVENT;
    }

    private static DateTimeOffset ReadTimestamp(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Timestamp, out var val) &&
            DateTimeOffset.TryParse(val, out var timestamp))
        {
            return timestamp;
        }

        return DateTimeOffset.UtcNow;
    }

    private static RoutingKey ReadReplyTo(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.ReplyTo, out var replyTo))
        {
            return new RoutingKey(replyTo);
        }

        return RoutingKey.Empty;
    }

    private static string ReadCorrelationId(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.CorrelationId, out var correlationId))
        {
            return correlationId;
        }

        return string.Empty;
    }

    private static string ReadSubject(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Subject, out var subject))
        {
            return subject;
        }

        return string.Empty;
    }

    private static CloudEventsType ReadType(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Type, out var type))
        {
            return new CloudEventsType(type);
        }

        return CloudEventsType.Empty;
    }

    private static Uri? ReadSource(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.Source, out var val)
            && Uri.TryCreate(val, UriKind.RelativeOrAbsolute, out var source))
        {
            return source;
        }

        return null;
    }

    private static Uri? ReadDataSchema(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.DataSchema, out var val)
            && Uri.TryCreate(val, UriKind.RelativeOrAbsolute, out var dataSchema))
        {
            return dataSchema;
        }

        return null;
    }
    
    private static TraceParent? ReadTraceParent(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.TraceParent, out var traceParent))
        {
            return new TraceParent(traceParent);
        }

        return null;
    }
    
    private static TraceState? ReadTraceState(MapField<string, string> attributes)
    {
        if (attributes.TryGetValue(HeaderNames.TraceState, out var traceState))
        {
            return new TraceState(traceState);
        }

        return null;
    }
    
    private static Baggage ReadBaggage(MapField<string, string> attributes)
    {
        var baggage = new Baggage();
        if (attributes.TryGetValue(HeaderNames.Baggage, out var val))
        {
            baggage.LoadBaggage(val);
        }

        return baggage;
    }

    public static PubsubMessage ToPubSubMessage(Message message, bool enableMessageOrdering, bool writeBaggage = true)
    {
        // The Google client refuses an ordering key unless message ordering is enabled; the partition key attribute
        // carries the key either way
        var pubSubMessage = new PubsubMessage
        {
            Data = ByteString.CopyFrom(message.Body.Memory.Span),
            OrderingKey = enableMessageOrdering ? message.Header.PartitionKey : string.Empty
        };

        AddHeaders(pubSubMessage.Attributes, message, writeBaggage);
        return pubSubMessage;
    }

    private static void AddHeaders(MapField<string, string> headers, Message message, bool writeBaggage)
    {
        headers.Add(HeaderNames.Id, message.Header.MessageId.Value);
        headers.Add(HeaderNames.Topic, message.Header.Topic.Value);
        headers.Add(HeaderNames.HandledCount, message.Header.HandledCount.ToString());
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
        headers.Add(HeaderNames.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
        headers.Add(HeaderNames.SpecVersion, message.Header.SpecVersion);
        headers.Add(HeaderNames.Source, message.Header.Source.ToString());
        headers.Add(HeaderNames.Timestamp, message.Header.TimeStamp.ToRfc3339());
        headers.Add(HeaderNames.ContentType, message.Header.ContentType.ToString());
        if (writeBaggage)
            headers.Add(HeaderNames.Baggage, message.Header.Baggage.ToString());

        if (message.Header.Type != CloudEventsType.Empty)
        {
            headers.Add(HeaderNames.Type, message.Header.Type.Value);
        }

        if (!string.IsNullOrEmpty(message.Header.CorrelationId))
        {
            headers.Add(HeaderNames.CorrelationId, message.Header.CorrelationId.Value);
        }

        if (!RoutingKey.IsNullOrEmpty(message.Header.ReplyTo))
        {
            headers.Add(HeaderNames.ReplyTo, message.Header.ReplyTo!);
        }

        if (!string.IsNullOrEmpty(message.Header.Subject))
        {
            headers.Add(HeaderNames.Subject, message.Header.Subject!);
        }

        if (message.Header.DataSchema != null)
        {
            headers.Add(HeaderNames.DataSchema, message.Header.DataSchema.ToString());
        }

        if (!TraceParent.IsNullOrEmpty(message.Header.TraceParent))
        {
            headers.Add(HeaderNames.TraceParent, message.Header.TraceParent.Value);
        }

        if (!TraceState.IsNullOrEmpty(message.Header.TraceState))
        {
            headers.Add(HeaderNames.TraceState, message.Header.TraceState.Value);
        }

        if (!PartitionKey.IsNullOrEmpty(message.Header.PartitionKey))
        {
            headers.Add(HeaderNames.PartitionKey, message.Header.PartitionKey.Value);
        }

        message.Header.Bag.Each(header =>
        {
            if (!headers.ContainsKey(header.Key) && !MessageHeader.IsLocalHeader(header.Key))
            {
                headers.Add(header.Key, header.Value.ToString()!);
            }
        });
    }
}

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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Paramore.Brighter.MessagingGateway.RMQ;

internal static class RmqRetry
{
    internal const int LEVELS = 16;
    private const int MAX_DELAY_SECONDS = (1 << LEVELS) - 1;
    internal const string DEFAULT_PREFIX = "brighter.requeue.v1";
    private const string RETRY_HEADER = "paramore.brighter.rmq.retry";
    private const string GENERATED_ID_HEADER = "paramore.brighter.rmq.generated-id";
    private const string WIRE_PROPERTIES_HEADER = "paramore.brighter.rmq.wire-properties";
    internal const string SEQUENCE_HEADER = "paramore.brighter.rmq.publish-sequence";

    static RmqRetry()
    {
        MessageHeader.RegisterLocalHeader(RETRY_HEADER);
        MessageHeader.RegisterLocalHeader(GENERATED_ID_HEADER);
        MessageHeader.RegisterLocalHeader(WIRE_PROPERTIES_HEADER);
    }

    internal static void MarkGeneratedId(Message delivery) => delivery.Header.Bag[GENERATED_ID_HEADER] = true;

    internal static void RecordWireProperties(Message delivery, RmqWireProperties properties) =>
        delivery.Header.Bag[WIRE_PROPERTIES_HEADER] = properties;

    internal static string Stage(string prefix, int level) => prefix + "." + level.ToString(CultureInfo.InvariantCulture);

    internal static int Seconds(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero || delay > TimeSpan.FromSeconds(MAX_DELAY_SECONDS))
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "RabbitMQ retry delays must be between zero and 65535 seconds.");
        return (int)((delay.Ticks + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    internal static string Binding(int level, string bit)
        => string.Concat(Enumerable.Repeat("*.", LEVELS - level - 1)) + bit + ".#";

    internal static string Destination(string queue)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(queue))).Replace("-", "");
    }

    internal sealed record Instructions(string Queue, string Prefix, int Seconds, int HandledCount,
        string? BodyContentType, Dictionary<string, RmqStoredHeader>? Headers, bool Base64Body = false,
        RmqWireProperties? WireProperties = null, string? SourceMessageId = null)
    {
        internal ReadOnlyMemory<byte> Payload(MessageBody body) =>
            Base64Body ? Convert.FromBase64String(body.Value) : body.Memory;

        internal (string Exchange, string Key) Route()
        {
            if (Seconds == 0)
                return (string.Empty, Queue);
            if (Seconds < 0 || Seconds > MAX_DELAY_SECONDS)
                throw new ArgumentOutOfRangeException(nameof(Seconds), "Invalid stored retry delay.");
            var bits = Convert.ToString(Seconds, 2);
            var key = string.Join(".", bits.PadLeft(LEVELS, '0').ToCharArray()) + "." + Destination(Queue);
            return (Stage(Prefix, bits.Length - 1), key);
        }
    }

    internal static bool IsRetry(Message message) => message.Header.Bag.ContainsKey(RETRY_HEADER);

    internal static Instructions? Read(Message message)
    {
        if (!message.Header.Bag.TryGetValue(RETRY_HEADER, out var value))
            return null;
        return JsonSerializer.Deserialize<Instructions>((string)value)
            ?? throw new FormatException("Invalid RabbitMQ retry instructions.");
    }

    private static Dictionary<string, object> WireHeaders(Message message, Instructions retry)
    {
        var fields = retry.Headers is { } stored
            ? stored.ToDictionary(field => field.Key, field => field.Value.Decode()!)
            : new Dictionary<string, object>(message.Header.Bag);
        fields.Remove("CC");
        fields.Remove("BCC");
        // Normalize persisted retries too, including rows that contain only one spelling.
        NormalizeEventId(fields, ReadId(fields, Message.OriginalMessageIdHeaderName) ?? message.Id.Value);
        var source = RmqWireProperties.ReadEventSource(fields, message.Header.Source).OriginalString;
        fields["cloudEvents_source"] = source;
        fields["cloudEvents:source"] = source;
        return fields;
    }

    private static void NormalizeEventId(Dictionary<string, object> fields, string deliveryId)
    {
        var underscore = ReadId(fields, "cloudEvents_id");
        var colon = ReadId(fields, "cloudEvents:id");
        // Older publishers seeded their preferred spelling with the AMQP delivery ID.
        var eventId = underscore == deliveryId ? colon ?? deliveryId : underscore ?? colon ?? deliveryId;
        fields["cloudEvents_id"] = eventId;
        fields["cloudEvents:id"] = eventId;
    }

    private static string? ReadId(Dictionary<string, object> fields, string key)
    {
        fields.TryGetValue(key, out var value);
        return value switch
        {
            string { Length: > 0 } id => id,
            byte[] { Length: > 0 } bytes => Encoding.UTF8.GetString(bytes),
            _ => null
        };
    }

    internal static bool IsTransportHeader(string name) => name == RETRY_HEADER || name == SEQUENCE_HEADER;

    internal static Message Create(Message message, ChannelName destination, TimeSpan delay, string prefix, RoutingKey? replayTopic = null)
    {
        if (string.IsNullOrEmpty(destination?.Value))
            throw new ArgumentException("A physical queue name is required.", nameof(destination));
        var seconds = Seconds(delay);
        var header = message.Header;
        var source = RmqWireProperties.ReadEventSource(header.Bag, header.Source);
        var id = replayTopic == null ? Id.Random() : OutboxId(replayTopic, destination!, header, source);
        var copy = CopyHeader(header, id, source, header.BagWithoutLocalHeaders());

        foreach (var key in copy.Bag.Keys.Where(IsPreviousDeliveryHeader).ToArray())
            copy.Bag.Remove(key);
        if (!copy.Bag.ContainsKey(Message.OriginalMessageIdHeaderName))
            copy.Bag[Message.OriginalMessageIdHeaderName] = message.Id.Value;

        NormalizeEventId(copy.Bag, message.Id.Value);

        var body = message.Body;
        Dictionary<string, RmqStoredHeader>? stored = null;
        if (replayTopic != null)
        {
            stored = copy.Bag.ToDictionary(field => field.Key, field => RmqStoredHeader.Encode(field.Value));
            copy.Bag.Clear();
            copy.Bag[Message.ProducerTopicHeaderName] = replayTopic.Value;
            copy.Bag[Message.PRODUCER_TYPE_HEADER_NAME] = CloudEventsType.Empty.Value;
            body = new MessageBody(Convert.ToBase64String(body.ToByteArray()));
        }
        header.Bag.TryGetValue(WIRE_PROPERTIES_HEADER, out var wireProperties);
        copy.Bag[RETRY_HEADER] = JsonSerializer.Serialize(new Instructions(destination!.Value, prefix,
            seconds, header.HandledCount, message.Body.ContentType?.ToString(), stored, Base64Body: replayTopic != null,
            WireProperties: wireProperties as RmqWireProperties, SourceMessageId: message.Id.Value));
        return new Message(copy, body) { Persist = true };
    }

    internal static Message ForWire(Message message, Instructions retry)
    {
        var fields = WireHeaders(message, retry);
        fields.Remove(RETRY_HEADER);
        var sourceId = retry.SourceMessageId ?? ReadId(fields, Message.OriginalMessageIdHeaderName) ?? message.Id.Value;
        var header = CopyHeader(message.Header, new Id(sourceId), message.Header.Source, fields);
        var body = new MessageBody(retry.Payload(message.Body),
            retry.BodyContentType == null ? message.Body.ContentType : new System.Net.Mime.ContentType(retry.BodyContentType),
            message.Body.CharacterEncoding);
        return new Message(header, body) { Persist = message.Persist };
    }

    private static MessageHeader CopyHeader(MessageHeader header, Id id, Uri source, Dictionary<string, object> fields)
    {
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
        var copy = new MessageHeader(id, header.Topic, header.MessageType,
#pragma warning restore CS0618
            source, header.Type, header.TimeStamp, header.CorrelationId, header.ReplyTo,
            header.ContentType, header.PartitionKey, header.DataSchema, header.Subject, header.HandledCount,
            header.WorkflowId, header.JobId, traceParent: header.TraceParent, traceState: header.TraceState,
            delayed: TimeSpan.Zero)
        {
            DataRef = header.DataRef,
            SpecVersion = header.SpecVersion,
            Bag = fields
        };
        foreach (var entry in header.Baggage)
            copy.Baggage.Add(entry.Key, entry.Value!);
        return copy;
    }

    private static Id OutboxId(RoutingKey replayTopic, ChannelName queue, MessageHeader header, Uri source)
    {
        if (Id.IsNullOrEmpty(header.MessageId) || header.Bag.ContainsKey(GENERATED_ID_HEADER))
            throw new ConfigurationException("RabbitMQ outbox retries require a publisher-supplied AMQP message ID or CloudEvents ID.");

        using var identity = new MemoryStream();
        using (var writer = new BinaryWriter(identity, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("brighter.rmq.retry.v1");
            writer.Write(replayTopic.Value);
            writer.Write(queue.Value);
            writer.Write(source.ToString());
            writer.Write(header.MessageId.Value);
        }

        identity.Position = 0;
        using var sha = SHA256.Create();
        var uuid = new byte[16];
        Array.Copy(sha.ComputeHash(identity), uuid, uuid.Length);
        // UUIDv8 with a SHA-256-derived payload. Guid's version field is little-endian.
        uuid[7] = (byte)((uuid[7] & 0x0f) | 0x80);
        uuid[8] = (byte)((uuid[8] & 0x3f) | 0x80);
        return new Id(new Guid(uuid).ToString("D"));
    }

    private static bool IsPreviousDeliveryHeader(string name) =>
        name is Message.DeliveryTagHeaderName or Message.RedeliveredHeaderName or "x-death" or "x-delay" or "x-dotnet-pub-seq-no" ||
        name.StartsWith("x-first-death-", StringComparison.Ordinal) ||
        name.StartsWith("x-last-death-", StringComparison.Ordinal);
}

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
using System.Globalization;
using System.Net.Mime;
using System.Text.Json;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter;

/// <summary>A Brighter metadata field whose value has a textual wire representation.</summary>
public sealed class WireField
{
    internal string Name { get; }
    internal string? BagKey { get; }
    internal Func<MessageHeader, string?> Get { get; }
    internal Action<MessageHeader, string?> Set { get; }
    internal bool KeepOnWire { get; }

    private WireField(string name, Func<MessageHeader, string?> get, Action<MessageHeader, string?> set,
        bool keepOnWire = false, string? bagKey = null)
    {
        Name = name;
        Get = get;
        Set = set;
        KeepOnWire = keepOnWire;
        BagKey = bagKey;
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    internal string? WireValue(string? value) => BagKey == null && value == string.Empty ? null : value;

    /// <summary>Maps <see cref="MessageHeader.TraceParent"/>.</summary>
    /// <value>The field containing the producer's W3C trace parent.</value>
    public static WireField TraceParent { get; } = new(nameof(TraceParent), h => h.TraceParent?.Value,
        (h, v) => h.TraceParent = v == null ? null : new TraceParent(v));

    /// <summary>Maps <see cref="MessageHeader.TraceState"/>.</summary>
    /// <value>The field containing the W3C trace state string.</value>
    public static WireField TraceState { get; } = new(nameof(TraceState), h => h.TraceState?.Value,
        (h, v) => h.TraceState = v == null ? null : new TraceState(v));

    /// <summary>Maps <see cref="MessageHeader.Baggage"/>.</summary>
    /// <value>The field containing the serialized baggage entries.</value>
    public static WireField Baggage { get; } = new(nameof(Baggage), h => h.Baggage.ToString(),
        (h, v) => h.Baggage = v == null ? new Baggage() : Observability.Baggage.FromString(v));

    /// <summary>Maps <see cref="MessageHeader.CorrelationId"/>.</summary>
    /// <value>The field containing the application correlation identifier as text.</value>
    public static WireField CorrelationId { get; } = new(nameof(CorrelationId), h => h.CorrelationId.Value,
        (h, v) => h.CorrelationId = v == null ? Id.Empty : new Id(v));

    /// <summary>Maps <see cref="MessageHeader.Subject"/>.</summary>
    /// <value>The field containing the event subject.</value>
    public static WireField Subject { get; } = new(nameof(Subject), h => h.Subject,
        (h, v) => h.Subject = v);

    /// <summary>Maps <see cref="MessageHeader.ReplyTo"/>.</summary>
    /// <value>The field containing the reply routing key.</value>
    public static WireField ReplyTo { get; } = new(nameof(ReplyTo), h => h.ReplyTo?.Value,
        (h, v) => h.ReplyTo = v == null ? RoutingKey.Empty : new RoutingKey(v));

    /// <summary>Maps <see cref="MessageHeader.DataSchema"/>.</summary>
    /// <value>The field containing the schema URI in its original spelling.</value>
    public static WireField DataSchema { get; } = new(nameof(DataSchema), h => h.DataSchema?.OriginalString,
        (h, v) => h.DataSchema = v == null ? null : new Uri(v, UriKind.RelativeOrAbsolute));

    /// <summary>Maps <see cref="MessageHeader.DataRef"/>.</summary>
    /// <value>The field containing the external data reference.</value>
    public static WireField DataRef { get; } = new(nameof(DataRef), h => h.DataRef,
        (h, v) => h.DataRef = v);

    /// <summary>Maps <see cref="MessageHeader.Type"/>.</summary>
    /// <value>The field containing the CloudEvents type name.</value>
    public static WireField Type { get; } = new(nameof(Type), h => h.Type.Value,
        (h, v) => h.Type = new CloudEventsType(v!), keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.Source"/>.</summary>
    /// <value>The field containing the event source URI in its original spelling.</value>
    public static WireField Source { get; } = new(nameof(Source), h => h.Source.OriginalString,
        (h, v) => h.Source = new Uri(v!, UriKind.RelativeOrAbsolute), keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.SpecVersion"/>.</summary>
    /// <value>The field containing the CloudEvents specification version.</value>
    public static WireField SpecVersion { get; } = new(nameof(SpecVersion), h => h.SpecVersion,
        (h, v) => h.SpecVersion = v!, keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.ContentType"/>.</summary>
    /// <value>The field containing the media type and its parameters.</value>
    public static WireField ContentType { get; } = new(nameof(ContentType), h => h.ContentType.ToString(),
        (h, v) => h.ContentType = new ContentType(v!), keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.Topic"/>.</summary>
    /// <value>The field containing the logical routing key.</value>
    public static WireField Topic { get; } = new(nameof(Topic), h => h.Topic.Value,
        (h, v) => h.Topic = new RoutingKey(v!), keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.PartitionKey"/>.</summary>
    /// <value>The field containing the partition or message group key.</value>
    public static WireField PartitionKey { get; } = new(nameof(PartitionKey), h => h.PartitionKey.Value,
        (h, v) => h.PartitionKey = new PartitionKey(v!), keepOnWire: true);

#pragma warning disable CS0618 // The legacy message type is part of the transport contract.
    /// <summary>Maps <see cref="MessageHeader.MessageType"/> for commands, events and documents.</summary>
    /// <value>The field for <c>MT_COMMAND</c>, <c>MT_EVENT</c> or <c>MT_DOCUMENT</c>. Other message types stay unchanged.</value>
    public static WireField MessageType { get; } = new(nameof(MessageType),
        h => IsApplicationMessageType(h.MessageType) ? h.MessageType.ToString() : null,
        (h, value) =>
        {
            if (!IsApplicationMessageType(h.MessageType)) return;
            h.MessageType = value switch
            {
                nameof(Brighter.MessageType.MT_COMMAND) => Brighter.MessageType.MT_COMMAND,
                nameof(Brighter.MessageType.MT_EVENT) => Brighter.MessageType.MT_EVENT,
                nameof(Brighter.MessageType.MT_DOCUMENT) => Brighter.MessageType.MT_DOCUMENT,
                _ => throw new ConfigurationException($"'{value}' is not an application message type.")
            };
        }, keepOnWire: true);

    private static bool IsApplicationMessageType(Brighter.MessageType type)
        => type is Brighter.MessageType.MT_COMMAND or Brighter.MessageType.MT_EVENT or Brighter.MessageType.MT_DOCUMENT;
#pragma warning restore CS0618

    /// <summary>Maps <see cref="MessageHeader.MessageId"/>.</summary>
    /// <value>The field containing the application message identifier.</value>
    public static WireField MessageId { get; } = new(nameof(MessageId), h => h.MessageId.Value,
        (h, v) => h.SetWireMessageId(new Id(v!)), keepOnWire: true);

    /// <summary>Maps <see cref="MessageHeader.TimeStamp"/>.</summary>
    /// <value>The field containing a timestamp written in invariant round-trip format.</value>
    public static WireField TimeStamp { get; } = new(nameof(TimeStamp), h => h.TimeStamp.ToString("O", CultureInfo.InvariantCulture),
        (h, v) => h.SetWireTimeStamp(DateTimeOffset.Parse(v!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)), keepOnWire: true);

    /// <summary>Maps a textual application entry in the Brighter header bag.</summary>
    /// <param name="key">The application bag key on the Brighter message.</param>
    /// <returns>The textual field to use as a rule source.</returns>
    public static WireField Bag(string key)
    {
        ValidateBagKey(key);
        return new WireField($"Bag[{key}]", h => ReadBag(h, key), (h, v) =>
        {
            if (v == null)
                h.Bag.Remove(key);
            else
                h.Bag[key] = v;
        }, bagKey: key);
    }

    internal static string? ReadBag(MessageHeader header, string key)
    {
        if (!header.Bag.TryGetValue(key, out var value) || value == null)
            return null;

        return value switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
            JsonElement { ValueKind: JsonValueKind.Null } => null,
            Guid id => id.ToString("D", CultureInfo.InvariantCulture),
            DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
            _ => throw new ConfigurationException($"The mapped bag entry '{key}' must contain a string, UUID or timestamp.")
        };
    }

    internal static string? ReadBagAlias(MessageHeader header, string key)
    {
        if (!header.Bag.TryGetValue(key, out var value) || value is null)
            return null;
        return value switch
        {
            string or Guid or DateTime or DateTimeOffset => ReadBag(header, key),
            JsonElement { ValueKind: JsonValueKind.String or JsonValueKind.Null } => ReadBag(header, key),
            JsonElement json => json.GetRawText(),
            _ => JsonSerializer.Serialize(value)
        };
    }

    internal static void ValidateBagKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || MessageHeader.IsLocalHeader(key)
            || key is Message.DeliveryTagHeaderName or Message.RedeliveredHeaderName or "ReceiptHandle")
            throw new ConfigurationException($"'{key}' is not an application bag key.");
    }
}

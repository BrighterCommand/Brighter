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
using System.Net.Mime;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Paramore.Brighter.JsonConverters;

namespace Paramore.Brighter;

/// <summary>Applies a declared mapping to a gateway that stores its message in a single payload.</summary>
public static class JsonWireMessage
{
    private const string METADATA_NAME = "$brighter";

    private static readonly ConditionalWeakTable<WireMessageMapping, WireMappingPlan> s_validated = new();

    /// <summary>Checks that this gateway can carry all destinations declared by the mapping.</summary>
    /// <param name="mapping">The publication or subscription mapping.</param>
    /// <returns>The validated mapping.</returns>
    public static WireMessageMapping? Validate(WireMessageMapping? mapping)
    {
        if (mapping != null) s_validated.GetValue(mapping, ValidatePlan);
        return mapping;
    }

    private static WireMappingPlan ValidatePlan(WireMessageMapping mapping)
    {
        mapping.Gateway.ForEachAttribute((field, name) => throw new ConfigurationException(
            $"The gateway has no native attribute '{name}' for {field.Name}. Use a JSON body or bag target."));
        mapping.Gateway.ValidateBagKeys(WireField.ValidateBagKey);
        if (mapping.MapsBodyRoot(METADATA_NAME))
            throw new ConfigurationException($"The top-level JSON property '{METADATA_NAME}' is reserved for Brighter delivery metadata.");
        return mapping.Gateway;
    }

    /// <summary>Encodes the message using the native envelope or, for a JSON body rule, the projected application object.</summary>
    /// <param name="message">The original message, including propagated trace context.</param>
    /// <param name="mapping">The publication's declared mapping.</param>
    /// <param name="serializeEnvelope">The gateway's existing envelope encoder. Defaults to Brighter JSON.</param>
    /// <param name="isRequeue">Allows a previously received text or binary envelope to retain its native format on redelivery.</param>
    /// <returns>The payload to publish.</returns>
    public static string Write(Message message, WireMessageMapping? mapping, Func<Message, string>? serializeEnvelope = null, bool isRequeue = false)
    {
        Validate(mapping);
        if (isRequeue)
            mapping = mapping?.ForLegacyBody(message.Body);
        var projected = mapping?.Write(message) ?? message;
        if (mapping is not null)
            RemoveLocalHeaders(projected.Header);

        if (mapping?.HasBodyTargets != true)
            return serializeEnvelope == null
                ? JsonSerializer.Serialize(projected, JsonSerialisationOptions.Options)
                : serializeEnvelope(projected);

        var body = ParseObject(projected.Body.Value);
        if (body.ContainsKey(METADATA_NAME))
            throw new WireMappingException($"The top-level JSON property '{METADATA_NAME}' is reserved for Brighter delivery metadata.");

        var metadata = new JsonObject
        {
            ["version"] = 1,
            ["header"] = JsonSerializer.SerializeToNode(projected.Header, JsonSerialisationOptions.Options)
        };
        if (projected.Body.ContentType?.ToString() != projected.Header.ContentType.ToString())
            metadata["bodyContentType"] = projected.Body.ContentType?.ToString();
        if (projected.Body.CharacterEncoding == CharacterEncoding.ASCII)
            metadata["bodyEncoding"] = "ASCII";
        body[METADATA_NAME] = metadata;
        return body.ToJsonString();
    }

    /// <summary>Decodes a projected application object, a foreign JSON object, or a native envelope from before mapping was enabled.</summary>
    /// <param name="wire">The payload after optional gateway normalization.</param>
    /// <param name="topic">The delivery topic to use for a foreign object that carries no Brighter header.</param>
    /// <param name="mapping">The subscription's declared mapping.</param>
    /// <param name="deserializeEnvelope">The gateway's decoder for a native non-JSON envelope. Defaults to Brighter JSON.</param>
    /// <returns>The reconstructed message, with fields assigned by the subscription mapping.</returns>
    public static Message Read(string wire, RoutingKey topic, WireMessageMapping? mapping, Func<string, Message>? deserializeEnvelope = null)
        => Read(wire, topic, mapping, deserializeEnvelope, null);

    /// <summary>Decodes a packet, using the durable transport identity when a foreign payload supplies no message ID.</summary>
    /// <param name="wire">The normalized payload.</param>
    /// <param name="topic">The logical delivery topic.</param>
    /// <param name="mapping">The subscription bindings, or null for the default decoder.</param>
    /// <param name="deserializeEnvelope">An optional native envelope decoder.</param>
    /// <param name="deliveryId">The stable transport identity when the sender supplied none.</param>
    /// <returns>The decoded Brighter message.</returns>
    public static Message Read(string wire, RoutingKey topic, WireMessageMapping? mapping, Func<string, Message>? deserializeEnvelope, Id? deliveryId)
    {
        var options = JsonSerialisationOptions.Options;
        if (mapping == null)
            return deserializeEnvelope == null ? ReadEnvelope(wire, options) : deserializeEnvelope(wire);

        Validate(mapping);
        if (deserializeEnvelope != null && (!mapping.HasBodyTargets || !wire.TrimStart().StartsWith("{", StringComparison.Ordinal)))
            return mapping.Read(deserializeEnvelope(wire), null, allowLegacyBody: true);

        using var document = JsonDocument.Parse(wire, new JsonDocumentOptions
        {
            AllowTrailingCommas = options.AllowTrailingCommas,
            CommentHandling = options.ReadCommentHandling,
            MaxDepth = options.MaxDepth
        });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("A mapped JSON payload must be an object.");

        if (mapping.HasBodyTargets && root.TryGetProperty(METADATA_NAME, out var metadata))
        {
            if (metadata.ValueKind != JsonValueKind.Object || !metadata.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1 ||
                !metadata.TryGetProperty("header", out var headerJson) || headerJson.ValueKind != JsonValueKind.Object)
                throw new JsonException($"Unrecognized '{METADATA_NAME}' metadata. Expected version 1 and a header.");

            var header = headerJson.Deserialize<MessageHeader>(options) ?? throw new JsonException("The mapped header is empty.");
            RestoreHeaderBag(mapping, header, headerJson, options);
            RemoveLocalHeaders(header);
            var body = JsonObject.Create(root)!;
            body.Remove(METADATA_NAME);
            var contentType = metadata.TryGetProperty("bodyContentType", out var content) && content.GetString() is { } mediaType
                ? new ContentType(mediaType) : header.ContentType;
            var encoding = CharacterEncoding.UTF8;
            if (metadata.TryGetProperty("bodyEncoding", out var bodyEncoding))
            {
                encoding = bodyEncoding.GetString() switch
                {
                    "ASCII" => CharacterEncoding.ASCII,
                    "UTF8" => CharacterEncoding.UTF8,
                    _ => throw new JsonException("The application JSON body must use ASCII or UTF8 encoding.")
                };
            }

            return mapping.Read(new Message(header, new MessageBody(body.ToJsonString(), contentType, encoding)));
        }

        if (!mapping.HasBodyTargets || (deserializeEnvelope == null && IsLegacyEnvelope(root, options)))
        {
            var message = root.Deserialize<Message>(options) ?? throw new JsonException("The Brighter envelope is empty.");
            if (TryProperty(root, nameof(Message.Header), options, out var headerJson))
                RestoreHeaderBag(mapping, message.Header, headerJson, options);
            RemoveLocalHeaders(message.Header);
            return mapping.Read(message, null, allowLegacyBody: true);
        }

        var foreignBody = new MessageBody(wire);
        var foreign = new Message(new MessageHeader(deliveryId ?? ContentId(topic, foreignBody), topic, MessageType.MT_EVENT), foreignBody);
        return mapping.Read(foreign);
    }

    /// <summary>Preserves the original payload and a stable identity for an unacceptable delivery.</summary>
    /// <param name="topic">The destination of the original delivery.</param>
    /// <param name="body">The payload before normalization.</param>
    /// <param name="deliveryId">The native identity, or null to derive it from the topic and payload.</param>
    /// <returns>An unacceptable delivery that can be correlated across redelivery.</returns>
    public static Message Failure(RoutingKey topic, MessageBody body, Id? deliveryId = null)
        => new(MessageHeader.FailureMessageHeader(topic, deliveryId ?? ContentId(topic, body)), body);

    private static Id ContentId(RoutingKey topic, MessageBody body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var topicBytes = Encoding.UTF8.GetBytes(topic.Value);
        hash.AppendData(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(topicBytes.Length)));
        hash.AppendData(topicBytes);
        hash.AppendData(body.ToByteArray());
        return new Id(Convert.ToBase64String(hash.GetHashAndReset()));
    }

    private static void RestoreHeaderBag(WireMessageMapping mapping, MessageHeader header, JsonElement wireHeader, JsonSerializerOptions options)
    {
        if (TryProperty(wireHeader, nameof(MessageHeader.Bag), options, out var bag))
            mapping.Gateway.RestoreBagStrings(header.Bag, bag);
    }

    private static JsonObject ParseObject(string wire)
        => JsonNode.Parse(wire) as JsonObject ?? throw new JsonException("A body mapping requires a JSON object.");

    private static Message ReadEnvelope(string wire, JsonSerializerOptions options)
        => JsonSerializer.Deserialize<Message>(wire, options) ?? throw new JsonException("The wire payload contained an empty Brighter message.");

    private static bool IsLegacyEnvelope(JsonElement root, JsonSerializerOptions options)
        => TryProperty(root, nameof(Message.Header), options, out var header) &&
           TryProperty(header, nameof(MessageHeader.MessageId), options, out _) &&
           TryProperty(header, nameof(MessageHeader.Topic), options, out _) &&
           TryProperty(root, nameof(Message.Body), options, out var body) &&
           TryProperty(body, nameof(MessageBody.Value), options, out _) &&
           TryProperty(body, nameof(MessageBody.CharacterEncoding), options, out _);

    private static bool TryProperty(JsonElement element, string clrName, JsonSerializerOptions options, out JsonElement value)
    {
        var name = options.PropertyNamingPolicy?.ConvertName(clrName) ?? clrName;
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(name, out value))
                return true;
            if (options.PropertyNameCaseInsensitive)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }
        }

        value = default;
        return false;
    }

    private static void RemoveLocalHeaders(MessageHeader header)
    {
        header.Bag = header.BagWithoutLocalHeaders();
        header.Bag.Remove("ReceiptHandle");
        header.Bag.Remove(Message.DeliveryTagHeaderName);
        header.Bag.Remove(Message.RedeliveredHeaderName);
    }
}

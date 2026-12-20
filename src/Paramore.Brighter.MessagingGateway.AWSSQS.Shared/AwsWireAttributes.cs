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
using System.Text.Json;
using System.Text.RegularExpressions;
using Paramore.Brighter.JsonConverters;

#if AWS_SDK_V4
namespace Paramore.Brighter.MessagingGateway.AWSSQS.V4;
#else
namespace Paramore.Brighter.MessagingGateway.AWSSQS;
#endif

internal static class AwsWireAttributes
{
    private static readonly Dictionary<string, WireField> s_nativeFields = new(StringComparer.Ordinal)
    {
        [HeaderNames.TraceParent] = WireField.TraceParent,
        [HeaderNames.TraceState] = WireField.TraceState,
        [HeaderNames.Baggage] = WireField.Baggage,
        [HeaderNames.Id] = WireField.MessageId,
        [HeaderNames.MessageType] = WireField.MessageType,
        [HeaderNames.CorrelationId] = WireField.CorrelationId,
        [HeaderNames.Subject] = WireField.Subject,
        [HeaderNames.DataSchema] = WireField.DataSchema,
        [HeaderNames.DataRef] = WireField.DataRef,
        [HeaderNames.Type] = WireField.Type,
        [HeaderNames.Source] = WireField.Source,
        [HeaderNames.SpecVersion] = WireField.SpecVersion,
        [HeaderNames.ReplyTo] = WireField.ReplyTo,
        [HeaderNames.ContentType] = WireField.ContentType,
        [HeaderNames.DataContentType] = WireField.ContentType,
        [HeaderNames.Time] = WireField.TimeStamp,
        [HeaderNames.Timestamp] = WireField.TimeStamp,
        [HeaderNames.Topic] = WireField.Topic
    };

    internal static void Validate(WireMessageMapping? mapping)
    {
        mapping?.Gateway.ForEachAttribute((field, name) =>
        {
            if (name.Length > 256 || !Regex.IsMatch(name, @"\A[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*\z")
                || name.StartsWith("AWS.", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Amazon.", StringComparison.OrdinalIgnoreCase))
                throw new ConfigurationException($"Invalid AWS message attribute name '{name}'.");

            if (HeaderNames.IsKnown(name) && (!s_nativeFields.TryGetValue(name, out var existing) || existing != field))
                throw new ConfigurationException($"AWS attribute '{name}' is reserved for a different field.");
        });
        mapping?.Gateway.ValidateBagKeys(name =>
        {
            if (name is HeaderNames.HandledCount or HeaderNames.DeduplicationId or "ReceiptHandle")
                throw new ConfigurationException($"AWS uses bag key '{name}' to manage deliveries.");
        });
    }

    internal static void ValidatePublication(WireMessageMapping? mapping, bool sendsSubjectAttribute)
    {
        Validate(mapping);
        if (mapping == null) return;
        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            HeaderNames.Id, HeaderNames.Topic, HeaderNames.MessageType, HeaderNames.ContentType,
            HeaderNames.Timestamp, HeaderNames.Bag, HeaderNames.CloudEventHeaders
        };
        if (!mapping.Gateway.IsMapped(WireField.CorrelationId)) names.Add(HeaderNames.CorrelationId);
        if (!mapping.Gateway.IsMapped(WireField.ReplyTo)) names.Add(HeaderNames.ReplyTo);
        if (sendsSubjectAttribute && !mapping.Gateway.IsMapped(WireField.Subject)) names.Add(HeaderNames.Subject);
        mapping.Gateway.ForEachAttribute((_, name) => names.Add(name));
        if (names.Count > 10)
            throw new ConfigurationException($"This publication can emit {names.Count} AWS message attributes; the limit is 10. Move an optional header or alias to a bag or body target.");
    }

    internal static Dictionary<string, object> ReadBag(string json, WireMessageMapping? mapping)
    {
        var options = JsonSerialisationOptions.Options;
        if (mapping == null)
            return JsonSerializer.Deserialize<Dictionary<string, object>>(json, options) ?? new();

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = options.AllowTrailingCommas,
            CommentHandling = options.ReadCommentHandling,
            MaxDepth = options.MaxDepth
        });
        var bag = document.RootElement.Deserialize<Dictionary<string, object>>(options) ?? new();
        mapping.Gateway.RestoreBagStrings(bag, document.RootElement);
        return bag;
    }

    internal static void RemoveEmptyMappedFields(Dictionary<string, string> cloudEvents, WireMessageMapping? mapping)
    {
        if (mapping?.Gateway.IsMapped(WireField.Baggage) == true)
            cloudEvents.Remove(HeaderNames.Baggage);
        if (mapping?.Gateway.IsMapped(WireField.DataSchema) == true)
            cloudEvents.Remove(HeaderNames.DataSchema);
    }

    internal static void ValidateValues(WireMessageMapping? mapping, Func<string, string?> readAttribute)
    {
        mapping?.Gateway.ForEachAttribute((field, name) =>
        {
            if (readAttribute(name) == string.Empty)
                throw new WireMappingException($"AWS cannot send an empty string for {field} in message attribute '{name}'. Use a body or bag target.");
        });
    }

    internal static void CheckAttributeCount(int count)
    {
        if (count > 10)
            throw new WireMappingException($"The mapped request has {count} attributes. SQS and raw SNS-to-SQS delivery support at most ten. Remove unused attributes in MapToWire or configure fewer mapped fields.");
    }
}

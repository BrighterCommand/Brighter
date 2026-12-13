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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ;

// Relational outboxes store bags as JSON, which cannot distinguish AMQP bytes, timestamps and numeric widths.
internal sealed record RmqStoredHeader(string Type, JsonElement Value)
{
    private static readonly Dictionary<string, Type> s_scalarTypes = new[]
    {
        typeof(string), typeof(bool), typeof(byte[]), typeof(byte), typeof(sbyte), typeof(short),
        typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(float), typeof(double), typeof(decimal)
    }.ToDictionary(type => type.Name, StringComparer.Ordinal);

    private static readonly JsonSerializerOptions s_options = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    internal static bool IsSupported(object? value) =>
        value is null or AmqpTimestamp or BinaryTableValue or IDictionary or IDictionary<string, object?> or IList ||
        IsScalar(value.GetType());

    private static bool IsScalar(Type type) => s_scalarTypes.TryGetValue(type.Name, out var allowed) && allowed == type;

    internal static RmqStoredHeader Encode(object? value)
    {
        if (value == null)
            return new("null", JsonSerializer.SerializeToElement<object?>(null));
        if (value is AmqpTimestamp timestamp)
            return new("timestamp", JsonSerializer.SerializeToElement(timestamp.UnixTime));
        if (value is BinaryTableValue binary)
            return new("binary", JsonSerializer.SerializeToElement(binary.Bytes));
        if (value is IDictionary<string, object?> fieldsByName)
            return new("table", JsonSerializer.SerializeToElement(fieldsByName.ToDictionary(field => field.Key, field => Encode(field.Value))));
        if (value is IDictionary table)
        {
            var fields = new Dictionary<string, RmqStoredHeader>();
            foreach (DictionaryEntry field in table)
                fields.Add((string)field.Key, Encode(field.Value));
            return new("table", JsonSerializer.SerializeToElement(fields));
        }
        if (value is IList list && value is not byte[])
            return new("array", JsonSerializer.SerializeToElement(list.Cast<object?>().Select(Encode)));

        var type = value.GetType();
        if (!IsScalar(type))
            throw new ConfigurationException($"Unsupported RabbitMQ retry header type {type.FullName}.");
        return new(type.Name, JsonSerializer.SerializeToElement(value, type, s_options));
    }

    internal object? Decode() => Type switch
    {
        "null" => null,
        "timestamp" => new AmqpTimestamp(Value.GetInt64()),
        "binary" => new BinaryTableValue(Value.GetBytesFromBase64()),
        "array" => Value.Deserialize<List<RmqStoredHeader>>()!.Select(field => field.Decode()).ToList(),
        "table" => Value.Deserialize<Dictionary<string, RmqStoredHeader>>()!
            .ToDictionary(field => field.Key, field => field.Value.Decode()),
        _ when s_scalarTypes.TryGetValue(Type, out var type) => Value.Deserialize(type, s_options),
        _ => throw new FormatException($"Unknown stored RabbitMQ header type {Type}.")
    };
}

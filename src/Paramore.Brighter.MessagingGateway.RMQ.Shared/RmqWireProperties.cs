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
using System.Net.Mime;
using System.Text;

namespace Paramore.Brighter.MessagingGateway.RMQ;

internal sealed record RmqWireProperties(string? Type, string? ContentType, string? CorrelationId, string? ContentEncoding = null,
    string? AppId = null, byte? Priority = null)
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);
    internal static readonly Uri DefaultSource = new(MessageHeader.DefaultSource);

    internal ContentType BodyContentType()
    {
        // Brighter publishers historically used AMQP Type for the body MIME type.
        // External publishers can omit it or use an application event name.
        if (!string.IsNullOrEmpty(Type))
        {
            try
            {
                return new ContentType(Type);
            }
            catch (FormatException)
            {
                // Use the declared ContentType for application event names.
            }
        }
        return new ContentType(ContentType ?? MediaTypeNames.Text.Plain);
    }

    internal static object? ReadHeaderValue(object? value)
    {
        if (value is not byte[] bytes)
            return value;
        try
        {
            return s_strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // AMQP long strings can contain arbitrary bytes.
            return bytes;
        }
    }

    internal static DateTimeOffset ReadEventTime<T>(IDictionary<string, T> headers, string timeHeader, long? amqpSeconds)
    {
        bool TryRead(string name, out DateTimeOffset time)
        {
            time = default;
            return headers.TryGetValue(name, out var value) && ReadHeaderValue(value) is string text
                && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time)
                && (!amqpSeconds.HasValue || time.ToUnixTimeSeconds() == amqpSeconds.Value);
        }

        // AMQP timestamps have whole-second precision. Prefer the event timestamp within
        // that second, preserving the existing AMQP precedence if the two instants conflict.
        var alternate = timeHeader == "cloudEvents_time" ? "cloudEvents:time" : "cloudEvents_time";
        if (TryRead(timeHeader, out var time) || TryRead(alternate, out time))
            return time;
        return amqpSeconds.HasValue ? DateTimeOffset.FromUnixTimeSeconds(amqpSeconds.Value) : DateTimeOffset.UtcNow;
    }

    internal static Uri ReadEventSource<T>(IDictionary<string, T> headers, Uri fallback)
    {
        Uri? ReadUri(string name)
        {
            if (headers.TryGetValue(name, out var value) && ReadHeaderValue(value) is string { Length: > 0 } text
                && Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri))
                return uri;
            return null;
        }

        var underscore = ReadUri("cloudEvents_source");
        var colon = ReadUri("cloudEvents:source");
        // An older gateway may have added its default source alongside the publisher's spelling.
        if (underscore == DefaultSource && colon != null)
            return colon;
        return underscore ?? colon ?? fallback;
    }
}

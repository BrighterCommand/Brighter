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

namespace Paramore.Brighter.MessagingGateway.MsSql;

/// <summary>
/// Configures a publication that writes to one SQL Server queue.
/// </summary>
public class MsSqlQueuePublication : Publication
{
    /// <inheritdoc />
    public override WireMessageMapping? WireMapping
    {
        get => base.WireMapping;
        set => base.WireMapping = JsonWireMessage.Validate(value);
    }

    /// <summary>
    /// Customizes the string the producer writes to the queue after applying the publication rules.
    /// </summary>
    /// <value>A delegate returning the queue payload, or <see langword="null"/> to send the message the gateway built.</value>
    public Func<Message, string, string>? MapToWire { get; set; }

    internal static string Encode(Message message, WireMessageMapping? mapping, Func<Message, string, string>? mapToWire, bool isRequeue = false)
    {
        var envelope = JsonWireMessage.Write(message, mapping, isRequeue: isRequeue);
        return mapToWire is null ? envelope : mapToWire(message, envelope)
            ?? throw new WireMappingException("The publication wire mapping returned a null payload.");
    }
}

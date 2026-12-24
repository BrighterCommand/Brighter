#region Licence

/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using Azure.Messaging;
using Azure.Messaging.ServiceBus;

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus;

public class AzureServiceBusPublication : Publication
{

    /// <inheritdoc/>
    public override WireMessageMapping? WireMapping
    {
        get => base.WireMapping;
        set
        {
            ASBConstants.ValidateWireMapping(value);
            base.WireMapping = value;
        }
    }

    /// <summary>Customizes the <see cref="ServiceBusMessage"/> after Brighter applies the publication settings and message headers.</summary>
    /// <value>A delegate returning the <see cref="ServiceBusMessage"/> to send, or <see langword="null"/> to send the message the gateway built.</value>
    public Func<Message, ServiceBusMessage, ServiceBusMessage>? MapToWire { get; set; }

    private TimeSpan? _timeToLive;

    /// <summary>
    /// Gets or sets the time to live applied to every message sent by this publication.
    /// </summary>
    /// <value>A positive duration, or <see langword="null"/> to use the queue or topic default.</value>
    /// <remarks>Azure Service Bus caps the message time to live at the entity's default time to live.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The duration is zero or negative.</exception>
    public TimeSpan? TimeToLive
    {
        get => _timeToLive;
        set
        {
            if (value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Time to live must be positive.");

            _timeToLive = value;
        }
    }
        
    /// <summary>
    /// Gets or sets whether to use a Service Bus queue instead of a topic.
    /// </summary>
    /// <value><see langword="true"/> to use a queue; otherwise, <see langword="false"/>. Defaults to <see langword="false"/>.</value>
    public bool UseServiceBusQueue { get; set; } = false;

    /// <summary>
    /// Gets or sets whether a binary message body, such as a compressed or encrypted payload, is sent as its original bytes.
    /// </summary>
    /// <value><see langword="true"/> to send the original bytes; <see langword="false"/> to send them as base64 text. Defaults to <see langword="false"/>.</value>
    /// <remarks>
    /// A body is binary when its <see cref="MessageBody.CharacterEncoding"/> is <see cref="CharacterEncoding.Raw"/> or
    /// <see cref="CharacterEncoding.Base64"/>. Brighter consumers do not decode base64 text, so set this to
    /// <see langword="true"/> when publishing payloads that a Brighter consumer decompresses or decrypts.
    /// Leave it <see langword="false"/> while any consumer decodes the base64 text itself.
    /// </remarks>
    public bool SendBinaryBodyAsBytes { get; set; } = false;
}

/// <summary>
/// Represents a publication for Azure Service Bus, associating a specific message type with the publication.
/// </summary>
/// <typeparam name="T">
/// The type of the request (message) that this publication handles.
/// This type must be a class and implement the <see cref="IRequest"/> interface.
/// </typeparam>
public class AzureServiceBusPublication<T> : AzureServiceBusPublication
    where T: class, IRequest
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AzureServiceBusPublication{T}"/> class.
    /// </summary>
    public AzureServiceBusPublication()
    {
        RequestType = typeof(T);
    }
}

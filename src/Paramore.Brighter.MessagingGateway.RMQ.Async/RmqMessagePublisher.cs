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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

/// <summary>
/// Class RmqMessagePublisher.
/// </summary>
internal sealed class RmqMessagePublisher
{
    private static readonly (WireField Field, string Header)[] s_optionalHeaders =
    [
        (WireField.TraceParent, HeaderNames.CLOUD_EVENTS_TRACE_PARENT),
        (WireField.TraceState, HeaderNames.CLOUD_EVENTS_TRACE_STATE),
        (WireField.Baggage, HeaderNames.W3C_BAGGAGE),
        (WireField.Subject, HeaderNames.CLOUD_EVENTS_SUBJECT),
        (WireField.DataSchema, HeaderNames.CLOUD_EVENTS_DATA_SCHEMA),
        (WireField.CorrelationId, HeaderNames.CORRELATION_ID),
#pragma warning disable CS0618 // Clear the legacy wire alias when moving tracestate.
        (WireField.TraceState, HeaderNames.CLOUD_EVENTS_TRACE_STATE_DEPRECATED),
#pragma warning restore CS0618
    ];

    private static readonly HashSet<string> _headersToReset =
    [
        HeaderNames.DELAY_MILLISECONDS,
        HeaderNames.MESSAGE_TYPE,
        HeaderNames.TOPIC,
        HeaderNames.HANDLED_COUNT,
        HeaderNames.DELIVERY_TAG,
        HeaderNames.CORRELATION_ID
    ];

    private readonly IChannel _channel;
    private readonly RmqMessagingGatewayConnection _connection;
    private readonly Func<Message, RmqWireMessage, RmqWireMessage>? _mapToWire;
    private readonly WireMessageMapping? _wireMapping;

    public RmqMessagePublisher(IChannel channel, RmqMessagingGatewayConnection connection,
        Func<Message, RmqWireMessage, RmqWireMessage>? mapToWire = null, WireMessageMapping? wireMapping = null)
    {
        if (channel is null)
        {
            throw new ArgumentNullException(nameof(channel));
        }

        if (connection is null)
        {
            throw new ArgumentNullException(nameof(connection));
        }

        _mapToWire = mapToWire;
        _wireMapping = wireMapping;
        _connection = connection;

        _channel = channel;
    }

    /// <summary>
    /// Publishes the message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> that cancels the Publish operation</param>
    /// <param name="mandatory">Return the message if no queue matches its routing key.</param>
    public async Task PublishMessageAsync(Message message, CancellationToken cancellationToken = default, bool mandatory = false)
    {
        if (_connection.Exchange is null)
            throw new InvalidOperationException("RMQMessagingGateway: No Exchange specified");

        var deliveryId = message.Id.Value;
        var retry = RmqRetry.Read(message);
        var (exchange, routingKey) = retry?.Route() ?? (_connection.Exchange.Name, message.Header.Topic.Value);
        var source = retry == null ? message : RmqRetry.ForWire(message, retry);
        Dictionary<string, string>? attributes = null;
        message = _wireMapping?.Write(source, out attributes) ?? source;
        var headers = AddCloudEventsHeaders(message);
        AddUserDefinedHeaders(message.Header.Bag, headers);
        if (_wireMapping is { } mapping)
        {
            foreach (var (field, key) in s_optionalHeaders)
            {
                if (mapping.MapsBag(key) && message.Header.Bag.TryGetValue(key, out var bagValue))
                    headers[key] = bagValue;
                else if (mapping.IsMapped(field))
                    headers.Remove(key);
            }
            foreach (var key in headers.Keys.Where(key => mapping.MapsAttribute(key) && !attributes!.ContainsKey(key)).ToArray())
                headers.Remove(key);
            foreach (var attribute in attributes!)
                headers[attribute.Key] = attribute.Value;
        }
        if (retry != null)
            headers[HeaderNames.HANDLED_COUNT] = retry.HandledCount;
        if (source.Header.Bag.ContainsKey(HeaderNames.DELIVERY_TAG))
            headers[HeaderNames.DELIVERY_TAG] = source.DeliveryTag.ToString();

        var properties = CreateBasicProperties(
            deliveryId,
            message.Header.TimeStamp,
            retry?.BodyContentType ?? message.Body.ContentType?.ToString() ?? MediaTypeNames.Text.Plain,
            message.Header.ContentType is not null ? message.Header.ContentType.ToString() : MediaTypeNames.Text.Plain,
            retry?.WireProperties,
            message.Header.ReplyTo?.Value ?? string.Empty,
            message.Persist,
            headers);
        var wire = new RmqWireMessage(properties, message.Body.Memory);
        if (_mapToWire != null)
        {
            wire = _mapToWire(source, wire);
            if (wire.Properties == null)
                throw new InvalidOperationException("MapToWire must return RabbitMQ message properties.");
        }
        await _channel.BasicPublishAsync(exchange, routingKey, mandatory, wire.Properties, wire.Body, cancellationToken);
    }

    private static Dictionary<string, object?> AddCloudEventsHeaders(Message message)
    {
        var headers = new Dictionary<string, object?>
        {
            // Cloud event
            [HeaderNames.CLOUD_EVENTS_ID] = message.Header.MessageId.Value,
            [HeaderNames.CLOUD_EVENTS_SPEC_VERSION] = message.Header.SpecVersion,
            [HeaderNames.CLOUD_EVENTS_TYPE] = message.Header.Type.Value,
            [HeaderNames.CLOUD_EVENTS_SOURCE] = message.Header.Source.ToString(),
            [HeaderNames.CLOUD_EVENTS_TIME] = message.Header.TimeStamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),

            // Brighter custom headers
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            [HeaderNames.MESSAGE_TYPE] = message.Header.MessageType.ToString(),
#pragma warning restore CS0618
            [HeaderNames.TOPIC] = message.Header.Topic.Value,
            [HeaderNames.HANDLED_COUNT] = message.Header.HandledCount,
        };

        if (!string.IsNullOrEmpty(message.Header.Subject))
        {
            headers.Add(HeaderNames.CLOUD_EVENTS_SUBJECT, message.Header.Subject);
        }

        if (message.Header.DataSchema != null)
        {
            headers.Add(HeaderNames.CLOUD_EVENTS_DATA_SCHEMA, message.Header.DataSchema.ToString());
        }

        if (!Id.IsNullOrEmpty(message.Header.CorrelationId))
            headers.Add(HeaderNames.CORRELATION_ID, message.Header.CorrelationId.Value);

        if (!string.IsNullOrEmpty(message.Header.TraceParent?.Value))
            headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_PARENT, message.Header.TraceParent?.Value!);

        if (!string.IsNullOrEmpty(message.Header.TraceState?.Value))
        {
            headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_STATE, message.Header.TraceState?.Value!);
#pragma warning disable CS0618 // Type or member is obsolete
            headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_STATE_DEPRECATED, message.Header.TraceState?.Value!);
#pragma warning restore CS0618 // Type or member is obsolete
        }

        if (message.Header.Baggage.Any())
            headers.Add(HeaderNames.W3C_BAGGAGE, message.Header.Baggage.ToString());
        return headers;
    }


    private void AddUserDefinedHeaders(IEnumerable<KeyValuePair<string, object>> fields, Dictionary<string, object?> headers)
    {
        foreach (var header in fields)
        {
            if (!_headersToReset.Contains(header.Key) && !RmqRetry.IsTransportHeader(header.Key) && !MessageHeader.IsLocalHeader(header.Key)
                && !(_wireMapping != null && RmqWireMessage.RequiredField(header.Key) is { } required && _wireMapping.IsMapped(required)))
            {
                headers[header.Key] = header.Value;
            }
        }
    }

    private static BasicProperties CreateBasicProperties(
        string id,
        DateTimeOffset timeStamp,
        string type,
        string contentType,
        RmqWireProperties? wire,
        string replyTo,
        bool persistMessage,
        IDictionary<string, object?>? headers = null)
    {
        var basicProperties = new BasicProperties
        {
            DeliveryMode =
                persistMessage
                    ? DeliveryModes.Persistent
                    : DeliveryModes.Transient, // delivery mode set to 2 if message is persistent or 1 if non-persistent
            ContentType = wire == null ? contentType : wire.ContentType,
            Type = wire == null ? type : wire.Type,
            ContentEncoding = wire?.ContentEncoding,
            AppId = wire?.AppId,
            CorrelationId = wire?.CorrelationId,
            MessageId = id,
            Timestamp = new AmqpTimestamp(timeStamp.ToUnixTimeSeconds())
        };

        if (wire?.Priority is byte priority)
            basicProperties.Priority = priority;

        if (!string.IsNullOrEmpty(replyTo))
        {
            basicProperties.ReplyTo = replyTo;
        }

        if (headers is not null)
        {
            foreach (var header in headers)
            {
                if (header.Value is not null && !RmqStoredHeader.IsSupported(header.Value))
                {
                    throw new ConfigurationException(
                        $"The value {header.Value} is type {header.Value.GetType()} for header {header.Key} value only supports the AMQP 0-8/0-9 standard entry types S, I, D, T and F, as well as the QPid-0-8 specific b, d, f, l, s, t, x and V types and the AMQP 0-9-1 A type.");
                }
            }

            basicProperties.Headers = headers;
        }

        return basicProperties;
    }
}

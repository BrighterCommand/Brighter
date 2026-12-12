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
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Sync
{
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

        private readonly IModel _channel;
        private readonly RmqMessagingGatewayConnection _connection;
        private readonly Func<Message, RmqWireMessage, RmqWireMessage>? _mapToWire;
        private readonly WireMessageMapping? _wireMapping;

        public RmqMessagePublisher(IModel channel, RmqMessagingGatewayConnection connection,
            Func<Message, RmqWireMessage, RmqWireMessage>? mapToWire = null, WireMessageMapping? wireMapping = null)
        {
            _mapToWire = mapToWire;
            _wireMapping = wireMapping;
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        }

        /// <summary>
        /// Publishes the message.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="mandatory">Return the message if no queue matches its routing key.</param>
        /// <param name="publishSequence">The channel sequence used to correlate a mandatory return.</param>
        public void PublishMessage(Message message, bool mandatory = false, ulong? publishSequence = null)
        {
            if (_connection.Exchange is null)
                throw new InvalidOperationException("RmqMessagePublisher.PublishMessage: Connections Exchange is null");

            var deliveryId = message.Id.Value;
            var retry = RmqRetry.Read(message);
            var (exchange, routingKey) = retry?.Route() ?? (_connection.Exchange.Name, message.Header.Topic.Value);
            var source = retry == null ? message : RmqRetry.ForWire(message, retry);
            Dictionary<string, string>? attributes = null;
            message = _wireMapping?.Write(source, out attributes) ?? source;
            var headers = AddCloudEventHeaders(message);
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

            var contentType = message.Header.ContentType ?? new ContentType(MediaTypeNames.Text.Plain);
            var bodyContentType = message.Body.ContentType ?? contentType;
            var properties = CreateBasicProperties(
                deliveryId,
                message.Header.TimeStamp,
                retry?.BodyContentType ?? bodyContentType.ToString(),
                contentType.ToString(),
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
            if (publishSequence.HasValue)
            {
                wire.Properties.Headers ??= new Dictionary<string, object>();
                wire.Properties.Headers[RmqRetry.SEQUENCE_HEADER] = (long)publishSequence.Value;
            }
            _channel.BasicPublish(exchange, routingKey, mandatory, wire.Properties, wire.Body);
        }

        private static Dictionary<string, object> AddCloudEventHeaders(Message message)
        {
            var headers = new Dictionary<string, object>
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
                headers.Add(HeaderNames.CLOUD_EVENTS_SUBJECT, message.Header.Subject!);

            if (message.Header.DataSchema != null)
                headers.Add(HeaderNames.CLOUD_EVENTS_DATA_SCHEMA, message.Header.DataSchema.ToString());

            if (message.Header.CorrelationId != string.Empty)
                headers.Add(HeaderNames.CORRELATION_ID, message.Header.CorrelationId?.Value!);

            if (!string.IsNullOrEmpty(message.Header.TraceParent?.Value))
                headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_PARENT, message.Header.TraceParent?.Value!);

            if (!string.IsNullOrEmpty(message.Header.TraceState?.Value))
                headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_STATE, message.Header.TraceState?.Value!);

            if (message.Header.Baggage.Any())
                headers.Add(HeaderNames.W3C_BAGGAGE, message.Header.Baggage.ToString());
            return headers;
        }

        private void AddUserDefinedHeaders(IEnumerable<KeyValuePair<string, object>> fields, Dictionary<string, object> headers)
        {
            foreach (var header in fields)
            {
                if (!_headersToReset.Contains(header.Key) && !MessageHeader.IsLocalHeader(header.Key) && !RmqRetry.IsTransportHeader(header.Key)
                    && !(_wireMapping != null && RmqWireMessage.RequiredField(header.Key) is { } required && _wireMapping.IsMapped(required)))
                {
                    headers[header.Key] = header.Value;
                }
            }
        }


        private IBasicProperties CreateBasicProperties(string id, DateTimeOffset timeStamp, string type, string contentType, RmqWireProperties? wire,
            string replyTo, bool persistMessage, IDictionary<string, object>? headers = null)
        {
            var basicProperties = _channel.CreateBasicProperties();

            basicProperties.DeliveryMode = (byte)(persistMessage ? 2 : 1); // delivery mode set to 2 if message is persistent or 1 if non-persistent
            basicProperties.ContentType = wire == null ? contentType : wire.ContentType;
            basicProperties.ContentEncoding = wire?.ContentEncoding;
            basicProperties.AppId = wire?.AppId;
            if (wire?.Priority is byte priority)
                basicProperties.Priority = priority;
            basicProperties.Type = wire == null ? type : wire.Type;
            if (wire?.CorrelationId != null)
                basicProperties.CorrelationId = wire.CorrelationId;
            basicProperties.MessageId = id;
            basicProperties.Timestamp = new AmqpTimestamp(timeStamp.ToUnixTimeSeconds());
            if (!string.IsNullOrEmpty(replyTo))
                basicProperties.ReplyTo = replyTo;

            if (!(headers is null))
            {
                foreach (var header in headers)
                {
                    if (!RmqStoredHeader.IsSupported(header.Value))
                        throw new ConfigurationException($"The value {header.Value} is type {header.Value.GetType()} for header {header.Key} value only supports the AMQP 0-8/0-9 standard entry types S, I, D, T and F, as well as the QPid-0-8 specific b, d, f, l, s, t, x and V types and the AMQP 0-9-1 A type.");
                }

                basicProperties.Headers = headers;
            }

            return basicProperties;
        }
    }
}


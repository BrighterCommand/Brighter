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
using System.Diagnostics;
using System.Globalization;
using System.Net.Mime;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Logging;
using Paramore.Brighter.MessagingGateway.AzureServiceBus.AzureServiceBusWrappers;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus;

/// <summary>
/// Creates a Brighter <see cref="Message"/> from an Azure Service Bus message.
/// </summary>
/// <param name="subscription">Subscription information, used to help populate the message</param>
public partial class AzureServiceBusMessageCreator(AzureServiceBusSubscription subscription)
{
    // The editable copy carries message content only. Settlement always uses the original delivery.
    private static readonly BinaryData s_emptyLockToken = new(Guid.Empty.ToByteArray());
    private readonly RoutingKey _topic = subscription.RoutingKey;
    private static readonly ILogger s_logger =
        ApplicationLogging.CreateLogger<AzureServiceBusMessageCreator>();

    private static readonly Uri s_defaultSourceUri = new(MessageHeader.DefaultSource);

    /// <summary>
    /// Maps an Azure Service Bus message to a Brighter <see cref="Message"/>.
    /// </summary>
    /// <remarks>
    /// The CloudEvents subject application property takes precedence over the native subject.
    /// When it is absent, wrappers implementing <see cref="IBrokeredMessageWithSubject"/> supply the native subject.
    /// Likewise, when the CloudEvents partition key is absent, wrappers implementing
    /// <see cref="IBrokeredMessageWithPartitionKey"/> supply the native partition key.
    /// When the CloudEvents trace parent is absent, a valid W3C <c>Diagnostic-Id</c> supplies the trace parent.
    /// </remarks>
    /// <param name="azureServiceBusMessage">The Azure Service Bus Message to map to a Brighter <see cref="Message"/></param>
    /// <returns></returns>
    public Message MapToBrighterMessage(IBrokeredMessageWrapper? azureServiceBusMessage)
    {
        if (azureServiceBusMessage is null)
        {
            Log.NullMessageReceived(s_logger, _topic, subscription.Name);
            return Message.FailureMessage(_topic);
        }

        var mapping = subscription.WireMapping;
        var normalize = subscription.MapFromWire;
        if (normalize == null && mapping == null)
            return DecodeMessage(azureServiceBusMessage);

        try
        {
            var wire = azureServiceBusMessage;
            if (normalize != null)
            {
                var normalized = normalize(BrokeredMessageWrapper.CreateEditableCopy(azureServiceBusMessage))
                    ?? throw new InvalidOperationException("MapFromWire returned a null Service Bus message.");
                var received = ServiceBusReceivedMessage.FromAmqpMessage(normalized.GetRawAmqpMessage(), s_emptyLockToken);
                wire = new BrokeredMessageWrapper(received);
            }
            var decoded = DecodeMessage(wire, azureServiceBusMessage);
            var message = mapping?.Read(decoded, key => wire.ApplicationProperties.TryGetValue(key, out var value) && value != null
                ? Convert.ToString(value, CultureInfo.InvariantCulture) : null) ?? decoded;
            SetDeliveryProperties(message.Header, azureServiceBusMessage);
            return message;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.WireMappingFailed(s_logger, exception, azureServiceBusMessage.Id);
            var failure = new Message(MessageHeader.FailureMessageHeader(_topic, azureServiceBusMessage.Id),
                new MessageBody(BrokeredMessageWrapper.GetFailurePayload(azureServiceBusMessage)));
            SetDeliveryProperties(failure.Header, azureServiceBusMessage);
            return failure;
        }
    }

    private static void SetDeliveryProperties(MessageHeader header, IBrokeredMessageWrapper delivery)
    {
        header.Bag[ASBConstants.LockTokenHeaderBagKey] = delivery.LockToken;
        header.Bag[ASBConstants.SequenceNumberBagKey] = delivery.SequenceNumber;
        if (delivery is BrokeredMessageWrapper { SessionId: { Length: > 0 } sessionId })
            header.Bag[ASBConstants.SessionIdKey] = sessionId;
    }

    private Message DecodeMessage(IBrokeredMessageWrapper azureServiceBusMessage, IBrokeredMessageWrapper? original = null)
    {
        if (azureServiceBusMessage.MessageBodyValue is null)
        {
            Log.NullMessageBodyReceived(s_logger, _topic, subscription.Name);
        }

        var bodyMemory = azureServiceBusMessage.MessageBodyMemory;

#if NETSTANDARD2_0
        Log.ReceivedMessage(
            s_logger,
            _topic,
            subscription.Name,
            System.Text.Encoding.UTF8.GetString(bodyMemory.ToArray())
        );
#else
        Log.ReceivedMessage(
            s_logger,
            _topic,
            subscription.Name,
            System.Text.Encoding.UTF8.GetString(bodyMemory.Span)
        );
#endif
        //TODO: Switch these to use the option type HeaderResult<T> for consistency with the rest of the codebase.
        MessageType messageType = GetMessageType(azureServiceBusMessage);
        var replyAddress = GetReplyAddress(azureServiceBusMessage);
        var handledCount = GetHandledCount(azureServiceBusMessage);
        var contentType = GetContentType(azureServiceBusMessage);
        var source = GetSource(azureServiceBusMessage);
        var type = GetCloudEventsType(azureServiceBusMessage);
        var time = GetCloudEventsTime(azureServiceBusMessage);
        var dataSchema = GetCloudEventsDataSchema(azureServiceBusMessage);
        var subject = GetCloudEventsSubject(azureServiceBusMessage);
        var traceParent = GetTraceParent(azureServiceBusMessage);
        var traceState = GetTraceState(azureServiceBusMessage);
        var baggage = GetBaggage(azureServiceBusMessage);
        var partitionKey = GetPartitionKey(azureServiceBusMessage);

        // TODO: We only support  a header based approach to Cloud Events at the moment, so we don't
        // have support here for Cloud Events JSON as the body. We should probably support that as well in the future.
        // https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/servicebus/Azure.Messaging.ServiceBus/samples/Sample11_CloudEvents.md

        var headers = new MessageHeader(
            messageId: azureServiceBusMessage.Id, 
            topic: new RoutingKey(_topic.Value),
            messageType: messageType, 
            source: source,
            type: type,
            timeStamp: time,
            correlationId: azureServiceBusMessage.CorrelationId,
            replyTo: new RoutingKey(replyAddress),
            contentType: contentType,
            handledCount: handledCount,
            dataSchema: dataSchema,
            subject: subject,
            delayed: TimeSpan.Zero,
            traceParent: traceParent,
            traceState: traceState,
            baggage: baggage,
            partitionKey: partitionKey
        );

        SetDeliveryProperties(headers, original ?? azureServiceBusMessage);
        var hasSession = headers.Bag.ContainsKey(ASBConstants.SessionIdKey);
        foreach (var property in azureServiceBusMessage.ApplicationProperties)
        {
            if ((hasSession || original != null) && ASBConstants.IsBagKey(property.Key, ASBConstants.SessionIdKey))
                continue;
            if (original != null && (ASBConstants.IsBagKey(property.Key, ASBConstants.LockTokenHeaderBagKey)
                || ASBConstants.IsBagKey(property.Key, ASBConstants.SequenceNumberBagKey)))
                continue;

            headers.Bag[property.Key] = property.Value;
        }

        var message = new Message(headers, new MessageBody(bodyMemory));
        return message;
    }

    private Baggage GetBaggage(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.Baggage,
                out object? property
            )
        )
        {
            Log.NoBaggageFound(s_logger, _topic, subscription.Name);
            return new Baggage();
        }

        var baggageString = property.ToString() ?? string.Empty;

        var baggage = new Baggage();
        baggage.LoadBaggage(baggageString);
        return baggage;
    }

    private Uri? GetCloudEventsDataSchema(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsSchema,
                out object? property
            )
        )
        {
            Log.NoCloudEventsDataSchema(s_logger, _topic, subscription.Name);
            return null;
        }

        // An AMQP null application property arrives as a null value, not an absent key, so this
        // must guard the value as well as the type — matching GetSource below
        if (property is not string dataSchema || string.IsNullOrEmpty(dataSchema))
        {
            Log.EmptyCloudEventsDataSchema(s_logger, _topic, subscription.Name);
            return null;
        }

        // CloudEvents defines dataschema as a URI-reference, which may be relative
        return Uri.TryCreate(dataSchema, UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
    }

    private string GetCloudEventsSubject(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsSubject,
                out object? property
            )
        )
        {
            if (azureServiceBusMessage is IBrokeredMessageWithSubject messageWithSubject
                && !string.IsNullOrEmpty(messageWithSubject.Subject))
                return messageWithSubject.Subject;

            Log.NoCloudEventsSubject(s_logger, _topic, subscription.Name);
            return string.Empty;
        }

        var subject = property?.ToString() ?? string.Empty;

        return subject;
    }

    private DateTimeOffset GetCloudEventsTime(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsTime,
                out object? property
            )
        )
        {
            Log.NoCloudEventsTime(s_logger, _topic, subscription.Name);
            return DateTimeOffset.UtcNow;
        }

        var time = property.ToString() ?? string.Empty;

        if (
            !string.IsNullOrEmpty(time)
            && DateTimeOffset.TryParse(time, out DateTimeOffset parsedTime)
        )
        {
            return parsedTime;
        }

        Log.InvalidCloudEventsTimeFormat(s_logger, _topic, subscription.Name);
        return DateTimeOffset.UtcNow;
    }

    private PartitionKey GetPartitionKey(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsParitionKey,
                out object? property
            )
        )
        {
            if (azureServiceBusMessage is IBrokeredMessageWithPartitionKey messageWithPartitionKey
                && !string.IsNullOrEmpty(messageWithPartitionKey.PartitionKey))
                return new PartitionKey(messageWithPartitionKey.PartitionKey);

            Log.NoCloudEventsPartitionKey(s_logger, _topic, subscription.Name);
            return PartitionKey.Empty;
        }

        return new PartitionKey(property?.ToString() ?? string.Empty);
    }

    private CloudEventsType GetCloudEventsType(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsType,
                out object? property
            )
        )
        {
            Log.NoCloudEventsType(s_logger, _topic, subscription.Name);
            return CloudEventsType.Empty;
        }

        return new CloudEventsType(property.ToString() ?? string.Empty);
    }

    private static ContentType GetContentType(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (!string.IsNullOrEmpty(azureServiceBusMessage.ContentType))
            return new ContentType(azureServiceBusMessage.ContentType);

        return new ContentType(MediaTypeNames.Text.Plain);
    }

    private static int GetHandledCount(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        var count = 0;
        if (
            azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.HandledCountHeaderBagKey,
                out object? property
            )
        )
        {
            int.TryParse(property.ToString(), out count);
        }

        return count;
    }

    private static MessageType GetMessageType(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.MessageTypeHeaderBagKey,
                out object? property
            )
        )
            return MessageType.MT_EVENT;

        return Enum.TryParse(property.ToString(), true, out MessageType messageType)
            ? messageType
            : MessageType.MT_EVENT;
    }

    private static string GetReplyAddress(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.ReplyToHeaderBagKey,
                out object? property
            )
        )
        {
            return string.Empty;
        }

        var replyAddress = property.ToString() ?? string.Empty;

        return replyAddress;
    }

    private Uri GetSource(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.CloudEventsSource,
                out object? property
            )
        )
        {
            Log.NoSourceFound(s_logger, _topic, subscription.Name);
            return s_defaultSourceUri;
        }

        if (property is not string sourceString || string.IsNullOrEmpty(sourceString))
        {
            Log.EmptyOrInvalidSource(s_logger, _topic, subscription.Name);
            return s_defaultSourceUri;
        }

        // CloudEvents defines source as a URI-reference, which may be relative
        return Uri.TryCreate(sourceString, UriKind.RelativeOrAbsolute, out var uri) ? uri : s_defaultSourceUri;
    }

    private TraceParent GetTraceParent(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.TraceParent,
                out object? property
            )
        )
        {
            if (azureServiceBusMessage.ApplicationProperties.TryGetValue("Diagnostic-Id", out var diagnosticProperty)
                && diagnosticProperty is string diagnosticId
                && ActivityContext.TryParse(diagnosticId, null, out _))
            {
                return new TraceParent(diagnosticId);
            }

            Log.NoTraceParentFound(s_logger, _topic, subscription.Name);
            return new TraceParent(string.Empty);
        }

        var traceParentString = property.ToString() ?? string.Empty;

        return new TraceParent(traceParentString);
    }

    private TraceState GetTraceState(IBrokeredMessageWrapper azureServiceBusMessage)
    {
        if (
            !azureServiceBusMessage.ApplicationProperties.TryGetValue(
                ASBConstants.TraceState,
                out object? property
            )
        )
        {
            Log.NoTraceStateFound(s_logger, _topic, subscription.Name);
            return new TraceState(string.Empty);
        }

        var traceStateString = property.ToString() ?? string.Empty;

        return new TraceState(traceStateString);
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Unable to map incoming Service Bus message {MessageId}")]
        public static partial void WireMappingFailed(ILogger logger, Exception exception, string messageId);

        [LoggerMessage(
            LogLevel.Warning,
            "Null message received from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NullMessageReceived(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "Null message body received from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NullMessageBodyReceived(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Debug,
            "Received message from topic {Topic} via subscription {ChannelName} with body {Request}"
        )]
        public static partial void ReceivedMessage(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName channelName,
            string request
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No baggage found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoBaggageFound(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        // dataschema is optional in CloudEvents, and since it is no longer substituted with a default
        // its absence is the normal outcome rather than something an operator needs to act on
        [LoggerMessage(
            LogLevel.Debug,
            "No Cloud Events data schema found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoCloudEventsDataSchema(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "Empty Cloud Events data schema in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void EmptyCloudEventsDataSchema(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No Cloud Events subject found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoCloudEventsSubject(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No Cloud Events time found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoCloudEventsTime(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "Invalid Cloud Events time format in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void InvalidCloudEventsTimeFormat(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No Cloud Events partition key found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoCloudEventsPartitionKey(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No Cloud Events type found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoCloudEventsType(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No source found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoSourceFound(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "Empty or invalid source in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void EmptyOrInvalidSource(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No trace parent found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoTraceParentFound(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );

        [LoggerMessage(
            LogLevel.Warning,
            "No trace state found in message from topic {Topic} via subscription {SubscriptionName}"
        )]
        public static partial void NoTraceStateFound(
            ILogger logger,
            RoutingKey topic,
            SubscriptionName subscriptionName
        );
    }
}

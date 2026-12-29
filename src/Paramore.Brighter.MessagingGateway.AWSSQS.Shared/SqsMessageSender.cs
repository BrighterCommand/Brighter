using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Logging;

#if AWS_SDK_V4
namespace Paramore.Brighter.MessagingGateway.AWSSQS.V4;
#else
namespace Paramore.Brighter.MessagingGateway.AWSSQS;
#endif

/// <summary>
/// Class responsible for sending a message to a SQS
/// </summary>
public partial class SqsMessageSender
{
    private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<SqsMessageSender>();
    private static readonly TimeSpan s_maxDelay = TimeSpan.FromSeconds(900);
    
    private readonly SqsPublication? _publication;
    private readonly string _queueUrl;
    private readonly AmazonSQSClient _client;

    /// <summary>
    /// Initialize the <see cref="SqsMessageSender"/>
    /// </summary>
    /// <param name="queueUrl">The queue ARN</param>
    /// <param name="client">The SQS Client</param>
    public SqsMessageSender(string queueUrl, AmazonSQSClient client)
        : this(queueUrl, client, null)
    {
    }

    internal SqsMessageSender(string queueUrl, AmazonSQSClient client, SqsPublication? publication)
    {
        _publication = publication;
        _queueUrl = queueUrl;
        _client = client;
    }
    
    /// <summary>
    /// Sending message via SQS
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="delay">The delay in ms. 0 is no delay. Defaults to 0</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> that cancels the Publish operation</param>
    /// <returns>The message id.</returns>
    public async Task<string?> SendAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken)
    {
        var request = CreateSendMessageRequest(message, delay);

        var response = await _client.SendMessageAsync(request, cancellationToken);
        if (response.HttpStatusCode is HttpStatusCode.OK or HttpStatusCode.Created
            or HttpStatusCode.Accepted)
        {
            return response.MessageId;
        }

        return null;
    }

    /// <summary>
    /// Send a batch of messages via SQS SendMessageBatch. The caller chunks to the
    /// AWS limit of 10 entries per batch.
    /// </summary>
    /// <param name="messages">The messages to send, at most 10.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> that cancels the operation</param>
    /// <exception cref="InvalidOperationException">One or more entries failed; the
    /// exception names each failed Brighter message id with the AWS error code.</exception>
    public async Task SendBatchAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        if (messages.Count == 0) return;
        if (messages.Count > 10)
            throw new ArgumentOutOfRangeException(nameof(messages), messages.Count,
                "SQS SendMessageBatch accepts at most 10 entries per batch.");

        var entries = messages.Select((message, index) =>
        {
            var single = CreateSendMessageRequest(message, null);
            return new SendMessageBatchRequestEntry
            {
                Id = index.ToString(CultureInfo.InvariantCulture),
                MessageBody = single.MessageBody,
                DelaySeconds = single.DelaySeconds,
                MessageAttributes = single.MessageAttributes,
                MessageGroupId = single.MessageGroupId,
                MessageDeduplicationId = single.MessageDeduplicationId
            };
        }).ToList();

        var response = await _client.SendMessageBatchAsync(
            new SendMessageBatchRequest { QueueUrl = _queueUrl, Entries = entries }, cancellationToken);

        if (response.Failed is { Count: > 0 })
        {
            var failures = response.Failed.Select(failed =>
            {
                var message = int.TryParse(failed.Id, out var index) && index >= 0 && index < messages.Count
                    ? messages[index]
                    : null;
                return $"{message?.Id.Value ?? failed.Id} ({failed.Code}: {failed.Message})";
            });
            throw new InvalidOperationException(
                $"SQS SendMessageBatch failed for {response.Failed.Count} of {messages.Count} messages: " +
                string.Join(", ", failures));
        }
    }

    private SendMessageRequest CreateSendMessageRequest(Message message, TimeSpan? delay)
    {
        Dictionary<string, string>? attributes = null;
        var projected = _publication?.WireMapping?.Write(message, out attributes) ?? message;
        var request = new SendMessageRequest
        {
            QueueUrl = _queueUrl,
            MessageBody = projected.Body.Value
        };

        SetMessageDelay(request, delay);
        SetFifoQueueProperties(request, message);
        SetMessageAttributes(request, projected);

        if (attributes != null)
            foreach (var attribute in attributes)
                request.MessageAttributes[attribute.Key] = new MessageAttributeValue { DataType = "String", StringValue = attribute.Value };

        if (_publication?.MapToWire is { } map)
            request = map(message, request) ?? throw new WireMappingException("MapToWire returned a null AWS request.");

        AwsWireAttributes.ValidateValues(_publication?.WireMapping, name =>
            request.MessageAttributes?.TryGetValue(name, out var attribute) == true ? attribute?.StringValue : null);

        if (_publication?.WireMapping != null || _publication?.MapToWire != null)
            AwsWireAttributes.CheckAttributeCount(request.MessageAttributes?.Count ?? 0);

        return request;
    }

    private static void SetMessageDelay(SendMessageRequest request, TimeSpan? delay)
    {
        delay ??= TimeSpan.Zero;
        if (delay > TimeSpan.Zero)
        {
            if (delay.Value > s_maxDelay)
            {
                delay = s_maxDelay;
                Log.DelaySetToMaximum(s_logger, delay);
            }

            request.DelaySeconds = (int)delay.Value.TotalSeconds;
        }
    }

    private static void SetFifoQueueProperties(SendMessageRequest request, Message message)
    {
        if (PartitionKey.IsNullOrEmpty(message.Header.PartitionKey))
        {
            return;
        }
        
        request.MessageGroupId = message.Header.PartitionKey;
        if (message.Header.Bag.TryGetValue(HeaderNames.DeduplicationId, out var deduplicationId))
        {
            request.MessageDeduplicationId = (string)deduplicationId;
        }
    }

    private void SetMessageAttributes(SendMessageRequest request, Message message)
    {
        var contentType = message.Header.ContentType ?? new ContentType(MediaTypeNames.Text.Plain);
        var messageAttributes = new Dictionary<string, MessageAttributeValue>
        {
            [HeaderNames.Id] = new() { StringValue = message.Header.MessageId, DataType = "String" },
            [HeaderNames.Topic] = new() { StringValue = _queueUrl, DataType = "String" },
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            [HeaderNames.MessageType] = new() { StringValue = message.Header.MessageType.ToString(), DataType = "String" },
#pragma warning restore CS0618
            [HeaderNames.ContentType] = new() { StringValue = contentType.ToString(), DataType = "String" },
            [HeaderNames.Timestamp] = new() { StringValue = Convert.ToString(message.Header.TimeStamp.ToRfc3339()), DataType = "String" }
        };

        if (!RoutingKey.IsNullOrEmpty(message.Header.ReplyTo))
            messageAttributes.Add(HeaderNames.ReplyTo, new MessageAttributeValue { StringValue = message.Header.ReplyTo, DataType = "String" });

        if (!string.IsNullOrEmpty(message.Header.Subject))
            messageAttributes.Add(HeaderNames.Subject, new MessageAttributeValue { StringValue = message.Header.Subject, DataType = "String" });

        if (!Id.IsNullOrEmpty(message.Header.CorrelationId))
            messageAttributes.Add(HeaderNames.CorrelationId, new MessageAttributeValue { StringValue = message.Header.CorrelationId, DataType = "String" });

        message.Header.Bag[HeaderNames.HandledCount] = message.Header.HandledCount.ToString(CultureInfo.InvariantCulture);

        var bagJson = System.Text.Json.JsonSerializer.Serialize(message.Header.BagWithoutLocalHeaders(), JsonSerialisationOptions.Options);
        messageAttributes[HeaderNames.Bag] = new() { StringValue = bagJson, DataType = "String" };
        var cloudEvents = CreateCloudEventHeaders(message);
        AwsWireAttributes.RemoveEmptyMappedFields(cloudEvents, _publication?.WireMapping);
        messageAttributes.Add(HeaderNames.CloudEventHeaders, new MessageAttributeValue
        {
            DataType = "String",
            StringValue = System.Text.Json.JsonSerializer.Serialize(cloudEvents, JsonSerialisationOptions.Options)
        });
        request.MessageAttributes = messageAttributes;
    }

    private static Dictionary<string, string> CreateCloudEventHeaders(Message message)
    {
        var contentType = message.Header.ContentType ?? new ContentType(MediaTypeNames.Text.Plain);
        var cloudEventHeaders = new Dictionary<string, string>
        {
            [HeaderNames.Id] = Convert.ToString(message.Header.MessageId),
            [HeaderNames.DataContentType] = contentType.ToString(),
            [HeaderNames.DataSchema] = message.Header.DataSchema?.ToString() ?? string.Empty,
            [HeaderNames.SpecVersion] = message.Header.SpecVersion,
            [HeaderNames.Type] = message.Header.Type.Value,
            [HeaderNames.Source] = message.Header.Source.ToString(),
            [HeaderNames.Time] = message.Header.TimeStamp.ToRfc3339(),
            [HeaderNames.Baggage] = message.Header.Baggage.ToString()
        };

        if (!string.IsNullOrEmpty(message.Header.Subject))
            cloudEventHeaders[HeaderNames.Subject] = message.Header.Subject!;

        if (message.Header.DataSchema != null)
            cloudEventHeaders[HeaderNames.DataSchema] = message.Header.DataSchema.ToString();

        if (message.Header.DataRef != null)
            cloudEventHeaders[HeaderNames.DataRef] = message.Header.DataRef;
        
        if (message.Header.TraceParent != null)
            cloudEventHeaders[HeaderNames.TraceParent] = message.Header.TraceParent.Value;

        if (message.Header.TraceState != null)
            cloudEventHeaders[HeaderNames.TraceState] = message.Header.TraceState.Value;

        return cloudEventHeaders;
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Set delay from {CurrentDelay} to 15min (SQS support up to 15min)")]
        public static partial void DelaySetToMaximum(ILogger logger, TimeSpan? currentDelay);
    }
}

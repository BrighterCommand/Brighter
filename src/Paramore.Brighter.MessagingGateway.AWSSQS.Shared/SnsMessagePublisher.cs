#region Licence

/* The MIT License (MIT)
Copyright © 2022 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using System.Net.Mime;
using System.Text.Json;
using System.Threading.Tasks;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;

#if AWS_SDK_V4
namespace Paramore.Brighter.MessagingGateway.AWSSQS.V4;
#else
namespace Paramore.Brighter.MessagingGateway.AWSSQS;
#endif

public class SnsMessagePublisher
{
    private readonly SnsPublication? _publication;
    private readonly string _topicArn;
    private readonly AmazonSimpleNotificationServiceClient _client;

    public SnsMessagePublisher(string topicArn, AmazonSimpleNotificationServiceClient client)
        : this(topicArn, client, null)
    {
    }

    internal SnsMessagePublisher(string topicArn, AmazonSimpleNotificationServiceClient client, SnsPublication? publication)
    {
        _publication = publication;
        _topicArn = topicArn;
        _client = client;
    }

    public async Task<string?> PublishAsync(Message message)
    {
        var publishRequest = CreatePublishRequest(message);
        
        var response = await _client.PublishAsync(publishRequest);
        if (response.HttpStatusCode is System.Net.HttpStatusCode.OK or System.Net.HttpStatusCode.Created
            or System.Net.HttpStatusCode.Accepted)
        {
            return response.MessageId;
        }

        return null;
    }

    /// <summary>
    /// Publish a batch of messages via SNS PublishBatch. The caller chunks to the
    /// AWS limit of 10 entries per batch.
    /// </summary>
    /// <param name="messages">The messages to publish, at most 10.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> that cancels the operation</param>
    /// <exception cref="InvalidOperationException">One or more entries failed; the
    /// exception names each failed Brighter message id with the AWS error code.</exception>
    public async Task PublishBatchAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        if (messages.Count == 0) return;
        if (messages.Count > 10)
            throw new ArgumentOutOfRangeException(nameof(messages), messages.Count,
                "SNS PublishBatch accepts at most 10 entries per batch.");

        var entries = messages.Select((message, index) =>
        {
            var single = CreatePublishRequest(message);
            return new PublishBatchRequestEntry
            {
                Id = index.ToString(CultureInfo.InvariantCulture),
                Message = single.Message,
                Subject = single.Subject,
                MessageAttributes = single.MessageAttributes,
                MessageGroupId = single.MessageGroupId,
                MessageDeduplicationId = single.MessageDeduplicationId
            };
        }).ToList();

        var response = await _client.PublishBatchAsync(
            new PublishBatchRequest { TopicArn = _topicArn, PublishBatchRequestEntries = entries },
            cancellationToken);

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
                $"SNS PublishBatch failed for {response.Failed.Count} of {messages.Count} messages: " +
                string.Join(", ", failures));
        }
    }

    private PublishRequest CreatePublishRequest(Message message)
    {
        Dictionary<string, string>? attributes = null;
        var projected = _publication?.WireMapping?.Write(message, out attributes) ?? message;
        var publishRequest = new PublishRequest(_topicArn, projected.Body.Value, projected.Header.Subject);
        
        ConfigureFifoSettings(message, publishRequest);

        publishRequest.MessageAttributes = BuildMessageAttributes(projected);

        if (attributes != null)
            foreach (var attribute in attributes)
                publishRequest.MessageAttributes[attribute.Key] = new MessageAttributeValue { DataType = "String", StringValue = attribute.Value };

        if (_publication?.MapToWire is { } map)
            publishRequest = map(message, publishRequest) ?? throw new WireMappingException("MapToWire returned a null AWS request.");

        AwsWireAttributes.ValidateValues(_publication?.WireMapping, name =>
            publishRequest.MessageAttributes?.TryGetValue(name, out var attribute) == true ? attribute?.StringValue : null);

        if (_publication?.WireMapping != null || _publication?.MapToWire != null)
            AwsWireAttributes.CheckAttributeCount(publishRequest.MessageAttributes?.Count ?? 0);

        return publishRequest;
    }

    private static void ConfigureFifoSettings(Message message, PublishRequest request)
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

    private Dictionary<string, MessageAttributeValue> BuildMessageAttributes(Message message)
    {
        var contentType = message.Header.ContentType ?? new ContentType(MediaTypeNames.Text.Plain);
        var messageAttributes = new Dictionary<string, MessageAttributeValue>
        {
            [HeaderNames.Id] = new (){ StringValue = message.Header.MessageId, DataType = "String" },
            [HeaderNames.Topic] = new() { StringValue = _topicArn, DataType = "String" },
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            [HeaderNames.MessageType] = new() { StringValue = message.Header.MessageType.ToString(), DataType = "String" },
#pragma warning restore CS0618
            [HeaderNames.ContentType] = new() { StringValue = contentType.ToString(), DataType = "String" },
            [HeaderNames.Timestamp] = new() { StringValue = Convert.ToString(message.Header.TimeStamp.ToRfc3339()), DataType = "String" },
        };

        if (!Id.IsNullOrEmpty(message.Header.CorrelationId))
            messageAttributes[HeaderNames.CorrelationId] = new MessageAttributeValue 
                { StringValue = Convert.ToString(message.Header.CorrelationId), DataType = "String" };
        
        if (!RoutingKey.IsNullOrEmpty(message.Header.ReplyTo))
            messageAttributes.Add(HeaderNames.ReplyTo, new MessageAttributeValue { StringValue = Convert.ToString(message.Header.ReplyTo), DataType = "String" });
        
        message.Header.Bag[HeaderNames.HandledCount] = message.Header.HandledCount.ToString(CultureInfo.InvariantCulture);

        var bagJson = JsonSerializer.Serialize(message.Header.BagWithoutLocalHeaders(), JsonSerialisationOptions.Options);
        messageAttributes[HeaderNames.Bag] = new MessageAttributeValue { StringValue = Convert.ToString(bagJson), DataType = "String" };

        var cloudEvents = CreateCloudEventHeaders(message);
        AwsWireAttributes.RemoveEmptyMappedFields(cloudEvents, _publication?.WireMapping);
        messageAttributes.Add(HeaderNames.CloudEventHeaders, new MessageAttributeValue
        {
            DataType = "String",
            StringValue = JsonSerializer.Serialize(cloudEvents, JsonSerialisationOptions.Options)
        });
        return messageAttributes;
    }

    private static Dictionary<string, string> CreateCloudEventHeaders(Message message)
    {
        var contentType = message.Header.ContentType ?? new ContentType(MediaTypeNames.Text.Plain);
        var cloudEventHeaders = new Dictionary<string, string>
        {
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
}

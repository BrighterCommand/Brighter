using System.Globalization;
using System.Text.Json;
using Amazon;
using Amazon.Scheduler;
using Amazon.Scheduler.Model;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.MessagingGateway.AWSSQS;
using Paramore.Brighter.Scheduler;
using Paramore.Brighter.Tasks;
using ResourceNotFoundException = Amazon.Scheduler.Model.ResourceNotFoundException;

namespace Paramore.Brighter.MessageScheduler.AWS;

/// <summary>
/// The AWS Scheduler implementation
/// </summary>
/// <param name="factory">The <see cref="AWSClientFactory"/>.</param>
/// <param name="timeProvider">The <see cref="System.TimeProvider"/>.</param>
/// <param name="getOrCreateMessageSchedulerId">The scheduler id generator for message.</param>
/// <param name="getOrCreateRequestSchedulerId">The scheduler id generator for request.</param>
/// <param name="scheduler">The <see cref="Scheduler"/> configuration</param>
/// <param name="schedulerGroup">The <see cref="SchedulerGroup"/> configuration</param>
public class AwsScheduler(
    AWSClientFactory factory,
    TimeProvider timeProvider,
    Func<Message, string> getOrCreateMessageSchedulerId,
    Func<IRequest, string> getOrCreateRequestSchedulerId,
    Scheduler scheduler,
    SchedulerGroup schedulerGroup) : IAmAMessageSchedulerAsync, IAmAMessageSchedulerSync, IAmARequestSchedulerAsyncWithContext,
    IAmARequestSchedulerSyncWithContext
{
    private readonly AwsSchedulerLookups _lookups = new();

    internal AwsScheduler(
        AWSClientFactory factory,
        TimeProvider timeProvider,
        Func<Message, string> getOrCreateMessageSchedulerId,
        Func<IRequest, string> getOrCreateRequestSchedulerId,
        Scheduler scheduler,
        SchedulerGroup schedulerGroup,
        AwsSchedulerLookups lookups)
        : this(factory, timeProvider, getOrCreateMessageSchedulerId, getOrCreateRequestSchedulerId, scheduler, schedulerGroup)
    {
        _lookups = lookups;
    }

    /// <inheritdoc />
    public async Task<string> ScheduleAsync(Message message, DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        if (at < timeProvider.GetUtcNow())
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, "Invalid at, it should be in the future");
        }

        return await ScheduleAsync(message, getOrCreateMessageSchedulerId(message), at, true, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string> ScheduleAsync(Message message, TimeSpan delay,
        CancellationToken cancellationToken = default)
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        var at = timeProvider.GetUtcNow().Add(delay);
        return await ScheduleAsync(message, getOrCreateMessageSchedulerId(message), at, true, cancellationToken);
    }

    /// <inheritdoc />
    public Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at,
        CancellationToken cancellationToken = default) where TRequest : class, IRequest
        => ScheduleAsync(request, type, at, null, cancellationToken);

    /// <inheritdoc />
    public async Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at,
        IRequestContext? requestContext, CancellationToken cancellationToken)
        where TRequest : class, IRequest
    {
        if (at < timeProvider.GetUtcNow())
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, "Invalid at, it should be in the future");
        }

        return await ScheduleCoreAsync(request, type, at, requestContext, true, cancellationToken);
    }

    private async Task<string> ScheduleCoreAsync<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at,
        IRequestContext? requestContext, bool async, CancellationToken cancellationToken)
        where TRequest : class, IRequest
    {
        var id = getOrCreateRequestSchedulerId(request);
        var message = new Message
        {
            Header =
                new MessageHeader(id, scheduler.SchedulerTopic, MessageType.MT_COMMAND,
                    subject: nameof(FireAwsScheduler)),
            Body = new MessageBody(JsonSerializer.Serialize(new FireAwsScheduler
            {
                SchedulerType = type,
                Async = async,
                RequestType = typeof(TRequest).FullName!,
                RequestData = JsonSerializer.Serialize(request, JsonSerialisationOptions.Options),
                RequestContextData = ScheduledRequestContext.Serialize(requestContext)
            }))
        };

        return await ScheduleAsync(message, id, at, async, cancellationToken);
    }

    /// <inheritdoc />
    public Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay,
        CancellationToken cancellationToken = default) where TRequest : class, IRequest
        => ScheduleAsync(request, type, delay, null, cancellationToken);

    /// <inheritdoc />
    public async Task<string> ScheduleAsync<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay,
        IRequestContext? requestContext, CancellationToken cancellationToken)
        where TRequest : class, IRequest
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        return await ScheduleCoreAsync(request, type, timeProvider.GetUtcNow().Add(delay), requestContext, true, cancellationToken);
    }

    /// <inheritdoc cref="IAmAMessageSchedulerAsync.ReSchedulerAsync(string,System.DateTimeOffset,System.Threading.CancellationToken)" />
    public async Task<bool> ReSchedulerAsync(string schedulerId, DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        if (at < timeProvider.GetUtcNow())
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, "Invalid at, it should be in the future");
        }

        return await ReSchedulerCoreAsync(schedulerId, at, cancellationToken);
    }

    private async Task<bool> ReSchedulerCoreAsync(string schedulerId, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = factory.CreateSchedulerClient();
            var res = await client.GetScheduleAsync(
                new GetScheduleRequest { Name = schedulerId, GroupName = schedulerGroup.Name }, cancellationToken);

            await client.UpdateScheduleAsync(
                new UpdateScheduleRequest
                {
                    Name = schedulerId,
                    GroupName = schedulerGroup.Name,
                    Target = res.Target,
                    ScheduleExpression = AtExpression(at),
                    ScheduleExpressionTimezone = "UTC",
                    State = ScheduleState.ENABLED,
                    ActionAfterCompletion = ActionAfterCompletion.DELETE,
                    FlexibleTimeWindow = scheduler.ToFlexibleTimeWindow()
                }, cancellationToken);

            return true;
        }
        catch (ResourceNotFoundException)
        {
            // Case the scheduler doesn't exist we are going to ignore it
            return false;
        }
    }

    /// <inheritdoc cref="IAmAMessageSchedulerAsync.ReSchedulerAsync(string,System.TimeSpan,System.Threading.CancellationToken)"/>
    public async Task<bool> ReSchedulerAsync(string schedulerId, TimeSpan delay,
        CancellationToken cancellationToken = default)
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        return await ReSchedulerCoreAsync(schedulerId, timeProvider.GetUtcNow().Add(delay), cancellationToken);
    }

    /// <inheritdoc cref="IAmAMessageSchedulerAsync.CancelAsync"/>
    public async Task CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = factory.CreateSchedulerClient();
            await client.DeleteScheduleAsync(new DeleteScheduleRequest { Name = id, GroupName = schedulerGroup.Name },
                cancellationToken);
        }
        catch (ResourceNotFoundException)
        {
            // Case the scheduler doesn't exist we are going to ignore it
        }
    }

    private ValueTask EnsureGroupExistsAsync(CancellationToken cancellationToken)
    {
        if (schedulerGroup.MakeSchedulerGroup == OnMissingSchedulerGroup.Assume ||
            _lookups.HasCheckedGroup(schedulerGroup.Name))
        {
            return new ValueTask();
        }

        return new ValueTask(CreateSchedulerGroup(cancellationToken));
    }

    private async Task CreateSchedulerGroup(CancellationToken cancellationToken)
    {
        var client = factory.CreateSchedulerClient();
        try
        {
            _ = await client.GetScheduleGroupAsync(new GetScheduleGroupRequest { Name = schedulerGroup.Name },
                cancellationToken);
        }
        catch (ResourceNotFoundException)
        {
            try
            {
                _ = await client.CreateScheduleGroupAsync(
                    new CreateScheduleGroupRequest { Name = schedulerGroup.Name, Tags = schedulerGroup.Tags },
                    cancellationToken);
            }
            catch (ConflictException)
            {
                // Ignoring due concurrency issue
            }
        }

        _lookups.CheckedGroup(schedulerGroup.Name);
    }

    private async Task<Target> CreateTargetAsync(string id, Message message, bool async)
    {
        var roleArn = scheduler.RoleArn;
        if (scheduler.UseMessageTopicAsTarget && !RoutingKey.IsNullOrEmpty(message.Header.Topic))
        {
            var topicArn = await GetTopicAsync(message);
            if (!string.IsNullOrEmpty(topicArn))
            {
                return new Target
                {
                    RoleArn = roleArn,
                    Arn = "arn:aws:scheduler:::aws-sdk:sns:publish",
                    Input = JsonSerializer.Serialize(ToPublishRequest(topicArn!, message))
                };
            }

            var queueUrl = await GetQueueAsync(message);
            if (!string.IsNullOrEmpty(queueUrl))
            {
                return new Target
                {
                    RoleArn = roleArn,
                    Arn = "arn:aws:scheduler:::aws-sdk:sqs:sendMessage",
                    Input = JsonSerializer.Serialize(ToSendMessageRequest(queueUrl!, message))
                };
            }
        }

        var schedulerMessage = message;
        if (message.Header.Subject != nameof(FireAwsScheduler))
        {
            schedulerMessage = new Message
            {
                Header =
                    new MessageHeader(id, scheduler.SchedulerTopic, MessageType.MT_COMMAND,
                        subject: nameof(FireAwsScheduler)),
                Body = new MessageBody(JsonSerializer.Serialize(
                    new FireAwsScheduler { Id = id, Async = async, Message = message },
                    JsonSerialisationOptions.Options))
            };
        }

        if (RoutingKey.IsNullOrEmpty(schedulerMessage.Header.Topic))
        {
            throw new ConfigurationException(
                "The message has to be sent through FireAwsScheduler, but no SchedulerTopicOrQueue is set on the AwsSchedulerFactory");
        }

        var messageSchedulerTopicArn = await GetTopicAsync(schedulerMessage);
        if (!string.IsNullOrEmpty(messageSchedulerTopicArn))
        {
            return new Target
            {
                RoleArn = roleArn,
                Arn = "arn:aws:scheduler:::aws-sdk:sns:publish",
                Input = JsonSerializer.Serialize(ToPublishRequest(messageSchedulerTopicArn!,
                    schedulerMessage))
            };
        }

        var messageSchedulerQueueUrl = await GetQueueAsync(schedulerMessage);
        if (!string.IsNullOrWhiteSpace(messageSchedulerQueueUrl))
        {
            return new Target
            {
                RoleArn = roleArn,
                Arn = "arn:aws:scheduler:::aws-sdk:sqs:sendMessage",
                Input = JsonSerializer.Serialize(ToSendMessageRequest(messageSchedulerQueueUrl!, schedulerMessage))
            };
        }

        throw new InvalidOperationException("Queue or Topic for Scheduler message not found");
    }

    private ValueTask<string?> GetTopicAsync(Message message)
    {
        if (_lookups.TryGetTopicArn(message.Header.Topic.Value, timeProvider.GetUtcNow(), out var topicArn))
        {
            return new ValueTask<string?>(topicArn);
        }

        return new ValueTask<string?>(GetTopicArnAsync(message.Header.Topic.Value));


        async Task<string?> GetTopicArnAsync(string topicName)
        {
            if (Arn.IsArn(topicName))
            {
                _lookups.FoundTopic(topicName, topicName);
                return topicName;
            }

            using var client = factory.CreateSnsClient();
            var topic = await client.FindTopicAsync(topicName);
            RememberTopicLookup(topicName, topic?.TopicArn);
            return topic?.TopicArn;
        }
    }

    private void RememberTopicLookup(string topicName, string? topicArn)
    {
        if (topicArn is null)
        {
            _lookups.FoundNoTopic(topicName, timeProvider.GetUtcNow());
        }
        else
        {
            _lookups.FoundTopic(topicName, topicArn);
        }
    }

    private ValueTask<string?> GetQueueAsync(Message message)
    {
        if (_lookups.TryGetQueueUrl(message.Header.Topic.Value, out var queueUrl))
        {
            return new ValueTask<string?>(queueUrl);
        }

        return new ValueTask<string?>(GetQueueUrlAsync(message.Header.Topic.Value));

        async Task<string?> GetQueueUrlAsync(string queueName)
        {
            if (Uri.TryCreate(queueName, UriKind.Absolute, out _))
            {
                _lookups.FoundQueue(queueName, queueName);
                return queueName;
            }

            using var client = factory.CreateSqsClient();
            try
            {
                var queue = await client.GetQueueUrlAsync(queueName);
                _lookups.FoundQueue(queueName, queue.QueueUrl);
                return queue.QueueUrl;
            }
            catch (Amazon.SQS.Model.QueueDoesNotExistException)
            {
                return null;
            }
        }
    }

    private static Dictionary<string, object?> ToPublishRequest(string topicArn, Message message)
    {
        if (Id.IsNullOrEmpty(message.Header.CorrelationId))
        {
            message.Header.CorrelationId = Id.Random();
        }

        var messageAttributes = new Dictionary<string, object>
        {
            [HeaderNames.Id] = new { StringValue = message.Header.MessageId.Value, DataType = "String" },
            [HeaderNames.Topic] = new { StringValue = topicArn, DataType = "String" },
            [HeaderNames.ContentType] = new { StringValue = message.Header.ContentType.ToString(), DataType = "String" },
            [HeaderNames.CloudEventHeaders] = new { StringValue = ToCloudEventHeadersJson(message), DataType = "String" },
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            [HeaderNames.MessageType] = new { StringValue = message.Header.MessageType.ToString(), DataType = "String" },
#pragma warning restore CS0618
            [HeaderNames.Timestamp] = new { StringValue = Convert.ToString(message.Header.TimeStamp), DataType = "String" },
            [HeaderNames.CorrelationId] = new { StringValue = Convert.ToString(message.Header.CorrelationId), DataType = "String" }
        };

        if (!RoutingKey.IsNullOrEmpty(message.Header.ReplyTo))
        {
            messageAttributes.Add(HeaderNames.ReplyTo, new { StringValue = message.Header.ReplyTo.Value, DataType = "String" });
        }

        messageAttributes[HeaderNames.Bag] = new { StringValue = ToBagJson(message), DataType = "String" };

        var request = new Dictionary<string, object?>
        {
            ["TopicArn"] = topicArn, 
            ["Subject"] = message.Header.Subject,
            ["Message"] = message.Body.Value,
            ["MessageAttributes"] = messageAttributes
        };

        if (!PartitionKey.IsNullOrEmpty(message.Header.PartitionKey))
        {
            request["MessageGroupId"] = message.Header.PartitionKey.Value;
        }

        if (message.Header.Bag.TryGetValue(HeaderNames.DeduplicationId, out var deduplicationId))
        {
            request["MessageDeduplicationId"] = deduplicationId;
        }

        return request;
    }

    private static string ToBagJson(Message message)
    {
        var bag = message.Header.BagWithoutLocalHeaders();
        bag[HeaderNames.HandledCount] = message.Header.HandledCount.ToString(CultureInfo.InvariantCulture);
        return JsonSerializer.Serialize(bag, JsonSerialisationOptions.Options);
    }

    private static string ToCloudEventHeadersJson(Message message)
    {
        var cloudEventHeaders = new Dictionary<string, string>
        {
            [HeaderNames.DataContentType] = message.Header.ContentType.ToString(),
            [HeaderNames.SpecVersion] = message.Header.SpecVersion,
            [HeaderNames.Type] = message.Header.Type.Value,
            [HeaderNames.Source] = message.Header.Source.OriginalString,
            [HeaderNames.Time] = message.Header.TimeStamp.ToRfc3339(),
            [HeaderNames.Baggage] = message.Header.Baggage.ToString()
        };

        AddWhenPresent(cloudEventHeaders, HeaderNames.Subject, message.Header.Subject);
        AddWhenPresent(cloudEventHeaders, HeaderNames.DataSchema, message.Header.DataSchema?.OriginalString);
        AddWhenPresent(cloudEventHeaders, HeaderNames.DataRef, message.Header.DataRef);
        AddWhenPresent(cloudEventHeaders, HeaderNames.TraceParent, message.Header.TraceParent?.Value);
        AddWhenPresent(cloudEventHeaders, HeaderNames.TraceState, message.Header.TraceState?.Value);
        return JsonSerializer.Serialize(cloudEventHeaders, JsonSerialisationOptions.Options);
    }

    private static void AddWhenPresent(Dictionary<string, string> headers, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            headers[name] = value!;
        }
    }

    private static Dictionary<string, object?> ToSendMessageRequest(string queueUrl, Message message)
    {
        var messageAttributes = new Dictionary<string, object>
        {
            [HeaderNames.Id] = new { StringValue = message.Header.MessageId.Value, DataType = "String" },
            [HeaderNames.Topic] = new { StringValue = queueUrl, DataType = "String" },
            [HeaderNames.ContentType] = new { StringValue = message.Header.ContentType.ToString(), DataType = "String" },
            [HeaderNames.CloudEventHeaders] = new { StringValue = ToCloudEventHeadersJson(message), DataType = "String" },
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            [HeaderNames.MessageType] = new { StringValue = message.Header.MessageType.ToString(), DataType = "String" },
#pragma warning restore CS0618
            [HeaderNames.Timestamp] = new { StringValue = Convert.ToString(message.Header.TimeStamp), DataType = "String" }
        };

        if (!RoutingKey.IsNullOrEmpty(message.Header.ReplyTo))
        {
            messageAttributes.Add(HeaderNames.ReplyTo, new { StringValue = message.Header.ReplyTo.Value, DataType = "String" });
        }

        if (!string.IsNullOrEmpty(message.Header.Subject))
        {
            messageAttributes.Add(HeaderNames.Subject, new { StringValue = message.Header.Subject, DataType = "String" });
        }

        if (!string.IsNullOrEmpty(message.Header.CorrelationId))
        {
            messageAttributes.Add(HeaderNames.CorrelationId, new { StringValue = message.Header.CorrelationId.Value, DataType = "String" });
        }

        messageAttributes[HeaderNames.Bag] = new { StringValue = ToBagJson(message), DataType = "String" };
        
        var request = new Dictionary<string, object?>
        {
            ["QueueUrl"] = queueUrl,
            ["MessageAttributes"] = messageAttributes, 
            ["MessageBody"] = message.Body.Value
        };
        
        if (!PartitionKey.IsNullOrEmpty(message.Header.PartitionKey))
        {
            request["MessageGroupId"] = message.Header.PartitionKey.Value;
        }

        if (message.Header.Bag.TryGetValue(HeaderNames.DeduplicationId, out var deduplicationId))
        {
            request["MessageDeduplicationId"] = deduplicationId;
        }

        return request;
    }

    private async Task<string> ScheduleAsync(
        Message message,
        string id,
        DateTimeOffset at,
        bool async,
        CancellationToken cancellationToken = default)
    {
        await EnsureGroupExistsAsync(cancellationToken);
        var target = await CreateTargetAsync(id, message, async);

        using var client = factory.CreateSchedulerClient();
        try
        {
            await client.CreateScheduleAsync(
                new CreateScheduleRequest
                {
                    Name = id,
                    GroupName = schedulerGroup.Name,
                    Target = target,
                    ScheduleExpression = AtExpression(at),
                    ScheduleExpressionTimezone = "UTC",
                    State = ScheduleState.ENABLED,
                    ActionAfterCompletion = ActionAfterCompletion.DELETE,
                    FlexibleTimeWindow = scheduler.ToFlexibleTimeWindow()
                }, cancellationToken);
        }
        catch (ConflictException)
        {
            if (scheduler.OnConflict == OnSchedulerConflict.Throw)
            {
                throw;
            }

            await client.UpdateScheduleAsync(
                new UpdateScheduleRequest
                {
                    Name = id,
                    GroupName = schedulerGroup.Name,
                    Target = target,
                    ScheduleExpression = AtExpression(at),
                    ScheduleExpressionTimezone = "UTC",
                    State = ScheduleState.ENABLED,
                    ActionAfterCompletion = ActionAfterCompletion.DELETE,
                    FlexibleTimeWindow = scheduler.ToFlexibleTimeWindow()
                }, cancellationToken);
        }

        return id;
    }

    private static string AtExpression(DateTimeOffset publishAt)
        => $"at({publishAt.ToUniversalTime():yyyy-MM-ddTHH:mm:ss})";

    /// <inheritdoc />
    public string Schedule(Message message, DateTimeOffset at)
    {
        if (at < timeProvider.GetUtcNow())
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, "Invalid at, it should be in the future");
        }

        return BrighterAsyncContext.Run(async () =>
            await ScheduleAsync(message, getOrCreateMessageSchedulerId(message), at, false));
    }

    /// <inheritdoc />
    public string Schedule(Message message, TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        var at = timeProvider.GetUtcNow().Add(delay);
        return BrighterAsyncContext.Run(() =>
            ScheduleAsync(message, getOrCreateMessageSchedulerId(message), at, false));
    }

    /// <inheritdoc />
    public string Schedule<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at)
        where TRequest : class, IRequest
        => Schedule(request, type, at, null);

    /// <inheritdoc />
    public string Schedule<TRequest>(TRequest request, RequestSchedulerType type, DateTimeOffset at,
        IRequestContext? requestContext)
        where TRequest : class, IRequest
    {
        if (at < timeProvider.GetUtcNow())
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, "Invalid at, it should be in the future");
        }

        return BrighterAsyncContext.Run(() => ScheduleCoreAsync(request, type, at, requestContext, false, CancellationToken.None));
    }

    /// <inheritdoc />
    public string Schedule<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay)
        where TRequest : class, IRequest
        => Schedule(request, type, delay, null);

    /// <inheritdoc />
    public string Schedule<TRequest>(TRequest request, RequestSchedulerType type, TimeSpan delay,
        IRequestContext? requestContext)
        where TRequest : class, IRequest
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        var at = timeProvider.GetUtcNow().Add(delay);
        return BrighterAsyncContext.Run(() => ScheduleCoreAsync(request, type, at, requestContext, false, CancellationToken.None));
    }

    /// <inheritdoc cref="IAmAMessageSchedulerSync.ReScheduler(string,System.DateTimeOffset)"/>
    public bool ReScheduler(string schedulerId, DateTimeOffset at)
        => BrighterAsyncContext.Run(() => ReSchedulerAsync(schedulerId, at));

    /// <inheritdoc cref="IAmAMessageSchedulerSync.ReScheduler(string,System.TimeSpan)"/>
    public bool ReScheduler(string schedulerId, TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "Invalid delay, it can't be negative");
        }

        var at = timeProvider.GetUtcNow().Add(delay);
        return BrighterAsyncContext.Run(() => ReSchedulerCoreAsync(schedulerId, at, CancellationToken.None));
    }

    /// <inheritdoc cref="IAmAMessageSchedulerSync.Cancel" />
    public void Cancel(string id)
        => BrighterAsyncContext.Run(() => CancelAsync(id));
}

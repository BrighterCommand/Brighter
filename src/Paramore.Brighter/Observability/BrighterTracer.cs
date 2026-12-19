#region Licence

/* The MIT License (MIT)
Copyright © 2024 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Paramore.Brighter.JsonConverters;

namespace Paramore.Brighter.Observability;

/// <summary>
/// The Brighter Tracer class abstracts the OpenTelemetry ActivitySource, providing a simple interface to create spans for Brighter
/// </summary>
public class BrighterTracer : IAmABrighterTracer
{
    internal const string ActiveClearBatchProperty = "Paramore.Brighter.ActiveClearBatch";
    internal const string RECEIVED_MESSAGE = "Paramore.Brighter.ReceivedMessage";
    private const string PreviousActivityCustomPropertyName = "Paramore.Brighter.PreviousActivity";
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="BrighterTracer"/> class.
    /// </summary>
    public BrighterTracer(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        var assemblyName = typeof(BrighterTracer).Assembly.GetName();
        var sourceName = assemblyName.Name;
        var version = assemblyName.Version?.ToString();
        ActivitySource = new(sourceName ?? BrighterSemanticConventions.SourceName, version ?? "Unknown");
    }

    /// <summary>
    /// The ActivitySource for the tracer
    /// </summary>
    public ActivitySource ActivitySource { get; }

    /// <summary>
    /// Dispose of the ActivitySource
    /// </summary>
    public void Dispose()
    {
        ActivitySource.Dispose();
    }

    internal static void RecordCancellation(Activity? span)
    {
        if (span is null || span.GetCustomProperty(BrighterSemanticConventions.CancelledEvent) is not null) return;

        span.SetCustomProperty(BrighterSemanticConventions.CancelledEvent, true);
        span.AddEvent(new ActivityEvent(BrighterSemanticConventions.CancelledEvent));
    }

    /// <summary>
    /// If an activity has an exception, then we should record it on the span
    /// </summary>
    /// <param name="span"></param>
    /// <param name="exceptions"></param>
    public void AddExceptionToSpan(Activity? span, IEnumerable<Exception> exceptions)
    {
        if (span == null ) return;

        var exceptionList = exceptions.ToArray();
        
        if (exceptionList.Length == 0) return;
        
        if (exceptionList .Length == 1)
        {
            span.AddException(exceptionList[0]);
            span.SetStatus(ActivityStatusCode.Error, exceptionList[0].Message);
            return;
        }

        var exception = new  AggregateException("Operation failed, see inner exceptions for details",  exceptionList); 
        span.AddException(exception);
        span.SetStatus(ActivityStatusCode.Error, exception.Message);
    }

    /// <summary>
    /// Create a span for a request in CommandProcessor
    /// </summary>
    /// <param name="operation">The <see cref="CommandProcessorSpanOperation"/> that tells us what type of span are we creating</param>
    /// <param name="request">What is the <see cref="IRequest"/> that we are tracking with this span</param>
    /// <param name="parentActivity">The parent <see cref="Activity"/>, if any, that we should assign to this span</param>
    /// <param name="links">Are there <see cref="ActivityLink"/>s to other spans that we should add to this span</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go</param>
    /// <returns>A span for the current request named request.name operation.name</returns>
    public Activity? CreateSpan<TRequest>(
        CommandProcessorSpanOperation operation, 
        TRequest request, 
        Activity? parentActivity = null,
        ActivityLink[]? links = null, 
        InstrumentationOptions options = InstrumentationOptions.All
    ) where TRequest : class, IRequest
    {
        var spanName = $"{request.GetType().Name} {operation.ToSpanName()}";
        var kind = ActivityKind.Internal;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options);
            
        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());
            tags.Add(BrighterSemanticConventions.RequestId, request.Id.ToString());
            tags.Add(BrighterSemanticConventions.RequestType, request.GetType().Name);
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName());
        }
        if (options.HasFlag(InstrumentationOptions.RequestBody))
            tags.Add(BrighterSemanticConventions.RequestBody, JsonSerializer.Serialize(request, JsonSerialisationOptions.Options));

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            links: links,
            startTime: now);
        
        Propogate(parentActivity, activity);

        Activity.Current = activity;

        return activity;
    }

 

    /// <summary>
    /// Create a span when we consume a message from a queue or stream. If the message has no propagated
    /// trace context, the span is created as a root span instead of inheriting the long-running pump span.
    /// </summary>
    /// <param name="operation">How did we obtain the message. InstrumentationOptions.Receive => pull; InstrumentationOptions.Process => push</param>
    /// <param name="message">What is the <see cref="Message"/> that we received; if they have a traceparentid we will use that as a parent for this trace</param>
    /// <param name="messagingSystem">What is the messaging system that we are receiving a message from</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go</param>
    /// <returns></returns>
    public Activity? CreateSpan(
       MessagePumpSpanOperation operation,
       Message message,
       MessagingSystem messagingSystem,
       InstrumentationOptions options = InstrumentationOptions.All,
       string? serializedHeader = null
    )
    {
        var spanName = $"{message.Header.Topic} {operation.ToSpanName()}";
        var kind = ActivityKind.Consumer;
        var parentId = message.Header.TraceParent?.Value;
        var traceState = message.Header.TraceState?.Value;
        var now = _timeProvider.GetUtcNow();
        
        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());

            tags.Add(BrighterSemanticConventions.CeType, message.Header.Type.Value);
            tags.Add(BrighterSemanticConventions.ReplyTo, message.Header.ReplyTo?.Value);
            tags.Add(BrighterSemanticConventions.HandledCount, message.Header.HandledCount);

            //Cloud Events
            tags.Add(BrighterSemanticConventions.CeMessageId, message.Id.Value);
            tags.Add(BrighterSemanticConventions.CeSource, message.Header.Source);
            tags.Add(BrighterSemanticConventions.CeVersion, "1.0");
            tags.Add(BrighterSemanticConventions.CeSubject, message.Header.Subject);
        }

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingDestination, message.Header.Topic);
            tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId, message.Header.PartitionKey.Value);
            tags.Add(BrighterSemanticConventions.MessageId, message.Id.Value);
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
            tags.Add(BrighterSemanticConventions.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
            tags.Add(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
            //reuse the header the receive span already serialized; serialize here only when there was no receive span
            tags.Add(BrighterSemanticConventions.MessageHeaders,
                serializedHeader ?? JsonSerializer.Serialize(message.Header, JsonSerialisationOptions.Options));
            tags.Add(BrighterSemanticConventions.ConversationId, message.Header.CorrelationId.Value);
            tags.Add(BrighterSemanticConventions.MessagingSystem, messagingSystem.ToMessagingSystemName());
        }

        if (options.HasFlag(InstrumentationOptions.RequestBody))
        {
            tags.Add(BrighterSemanticConventions.MessageBody, message.Body.Value);
        }
        
        var activity = StartConsumerActivity(
            spanName,
            kind,
            parentId,
            tags,
            now);

        if (activity == null)
            return Activity.Current;

        try
        {
            activity.TraceStateString = traceState;

            Activity.Current = activity;

            return activity;
        }
        catch (Exception ex)
        {
            //the activity is already started; end it here so a throw during enrichment cannot leak it past the caller
            activity.SetStatus(ActivityStatusCode.Error, ex.Message);
            EndSpan(activity);
            throw;
        }
    }

    /// <summary>
    /// Creates a root receive span before the broker call so that the span's <see cref="Activity.Duration"/> reflects
    /// only broker latency without inheriting the long-running pump span. Tags derived from the received
    /// <see cref="Message"/> are added later via <see cref="EnrichReceiveSpan"/>.
    /// </summary>
    /// <param name="topic">The <see cref="RoutingKey"/> we are receiving from</param>
    /// <param name="messagingSystem">The <see cref="MessagingSystem"/> we are receiving from</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go</param>
    /// <returns>The receive span, or null if the <see cref="ActivitySource"/> has no listeners</returns>
    public Activity? CreateReceiveSpan(
        RoutingKey topic,
        MessagingSystem messagingSystem,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        var operation = MessagePumpSpanOperation.Receive;
        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingDestination, topic);
            tags.Add(BrighterSemanticConventions.MessagingSystem, messagingSystem.ToMessagingSystemName());
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName());
        }

        var activity = StartRootActivity(
            $"{topic} {operation.ToSpanName()}",
            ActivityKind.Consumer,
            tags,
            _timeProvider.GetUtcNow());

        if (activity is not null)
            Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// Enriches a receive span (created via <see cref="CreateReceiveSpan"/>) with tags derived from a received message,
    /// and propagates the producer's tracestate and baggage onto the consumer side.
    /// </summary>
    /// <param name="span">The receive span to enrich; no-op if null</param>
    /// <param name="message">The <see cref="Message"/> that was received</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go</param>
    public string? EnrichReceiveSpan(
        Activity? span,
        Message message,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        if (span is null || message is null) return null;

#pragma warning disable CS0618 // Message types still identify pump control signals.
        span.SetCustomProperty(RECEIVED_MESSAGE,
            !message.IsEmpty && message.Header.MessageType != MessageType.MT_QUIT);
#pragma warning restore CS0618

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            span.AddTag(BrighterSemanticConventions.CeType, message.Header.Type.Value);
            span.AddTag(BrighterSemanticConventions.ReplyTo, message.Header.ReplyTo?.Value);
            span.AddTag(BrighterSemanticConventions.HandledCount, message.Header.HandledCount);
            span.AddTag(BrighterSemanticConventions.CeMessageId, message.Id.Value);
            span.AddTag(BrighterSemanticConventions.CeSource, message.Header.Source);
            span.AddTag(BrighterSemanticConventions.CeVersion, "1.0");
            span.AddTag(BrighterSemanticConventions.CeSubject, message.Header.Subject);
        }

        string? serializedHeader = null;

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            span.AddTag(BrighterSemanticConventions.MessagingDestinationPartitionId, message.Header.PartitionKey.Value);
            span.AddTag(BrighterSemanticConventions.MessageId, message.Id.Value);
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
            span.AddTag(BrighterSemanticConventions.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
            span.AddTag(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
            //returned so the process span can reuse it instead of serializing the header again
            serializedHeader = JsonSerializer.Serialize(message.Header, JsonSerialisationOptions.Options);
            span.AddTag(BrighterSemanticConventions.MessageHeaders, serializedHeader);
            span.AddTag(BrighterSemanticConventions.ConversationId, message.Header.CorrelationId.Value);
        }

        if (options.HasFlag(InstrumentationOptions.RequestBody))
            span.AddTag(BrighterSemanticConventions.MessageBody, message.Body.Value);

        // not set in CreateReceiveSpan because the tracestate comes from the message, unknown until the broker call returns
        if (!string.IsNullOrEmpty(message.Header.TraceState?.Value))
            span.TraceStateString = message.Header.TraceState!.Value;

        return serializedHeader;
    }

    /// <summary>
    /// Propagates the producer's baggage onto the consumer side for a received message: lifts the message's
    /// <see cref="MessageHeader.CorrelationId"/> into its <see cref="MessageHeader.Baggage"/> and sets it as the ambient
    /// OpenTelemetry baggage for the current execution context. Called by the pump for a received message, gated on a
    /// receive span existing (sampled in, instrumentation enabled), mirroring the historic span-scoped propagation.
    /// </summary>
    /// <param name="message">The <see cref="Message"/> that was received</param>
    public void PropagateConsumerContext(Message message)
    {
        //the pump calls this before its own null-message check, so guard against a broker that returned no message
        if (message is null) return;

        if (!string.IsNullOrEmpty(message.Header.CorrelationId))
            message.Header.Baggage.Add("correlationId", message.Header.CorrelationId.Value);
        OpenTelemetry.Baggage.SetBaggage(message.Header.Baggage);
    }

    /// <summary>
    /// Creates a span for an archive operation. Because a sweeper may not create an external bus, but just use the archiver directly, we
    /// check for this existing and then recreate directly in the archive provider if it does not exist
    /// </summary>
    /// <param name="parentActivity">A parent activity that called this one</param>
    /// <param name="dispatchedSince">The minimum age of a row to be archived</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <returns></returns>
    public Activity? CreateArchiveSpan(
        Activity? parentActivity,
        TimeSpan dispatchedSince,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        var operation = CommandProcessorSpanOperation.Archive;
        var spanName = $"{BrighterSemanticConventions.ArchiveMessages} {operation.ToSpanName()}";
        var kind = ActivityKind.Producer;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();
        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName()); 
            tags.Add(BrighterSemanticConventions.ArchiveAge, dispatchedSince.TotalMilliseconds);
        }
        
        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            startTime: now);
        
        Propogate(parentActivity, activity);
        
        Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// Create a span for a request in CommandProcessor
    /// </summary>
    /// <param name="parentActivity">The parent <see cref="Activity"/>, if any, that we should assign to this span</param>
    /// <param name="links">Are there <see cref="ActivityLink"/> to other spans that we should add to this span</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <returns>A span (or dotnet Activity) for the current request named request.name operation.name</returns>
    public Activity? CreateBatchSpan<TRequest>(
        Activity? parentActivity = null,
        ActivityLink[]? links = null, 
        InstrumentationOptions options = InstrumentationOptions.All
    ) where TRequest : class, IRequest
    {
        var requestType = typeof(TRequest);
        var operation = CommandProcessorSpanOperation.Create;
        
        var spanName = $"{requestType.Name} {operation.ToSpanName()}";
        var kind = ActivityKind.Internal;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();
        
        var tags = GetNewTagsCollection(options);
        
        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());
            tags.Add(BrighterSemanticConventions.RequestType, requestType.Name);
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName());
        }

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            links: links,
            startTime: now);
        
        Propogate(parentActivity, activity);
        
        Activity.Current = activity;

        return activity;
    }

    /// <inheritdoc />
    public Activity? CreateClaimCheckSpan(ClaimCheckSpanInfo info, InstrumentationOptions options = InstrumentationOptions.All)
    {
        var spanName = $"{info.Operation.ToSpanName()} {info.ProviderName} {info.BucketName}";

        const ActivityKind kind = ActivityKind.Client;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options, BrighterSemanticConventions.ClaimCheckInstrumentationDomain);
        
        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.ClaimCheckOperation, info.Operation.ToSpanName());
        }

        if (options.HasFlag(InstrumentationOptions.ClamCheck))
        {
            tags.Add(BrighterSemanticConventions.ClaimCheckProvider, info.ProviderName);
            tags.Add(BrighterSemanticConventions.ClaimCheckBucketName, info.BucketName);
            tags.Add(BrighterSemanticConventions.ClaimCheckId, info.Id);
            
            if (info.ContentLenght.HasValue)
            {
                tags[BrighterSemanticConventions.ClaimCheckContentLenght] = info.ContentLenght;
            }
            
            if (info.Attributes != null)
            {
                foreach (var attribute in  info.Attributes)
                {
                    tags.Add(attribute.Key, attribute.Value);
                }
            }
        }

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            tags: tags,
            startTime: now);

        Activity.Current = activity;
        return activity;
    }

    /// <inheritdoc />
    public Activity? CreateCircuitBreakerSpan(CircuitBreakerSpanInfo info, InstrumentationOptions options = InstrumentationOptions.All)
    {
        var spanName = $"{info.Topic} {info.Operation.ToSpanName()}";

        const ActivityKind kind = ActivityKind.Internal;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options, BrighterSemanticConventions.CircuitBreakerInstrumentationDomain);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.Operation, info.Operation.ToSpanName());
        }

        if (options.HasFlag(InstrumentationOptions.CircuitBreaker))
        {
            tags.Add(BrighterSemanticConventions.CircuitBreakerTopic, info.Topic.Value);
            tags.Add(BrighterSemanticConventions.CircuitBreakerCooldownCount, info.CooldownCount);

            if (info.CooldownDuration is { } cooldownDuration)
                tags.Add(BrighterSemanticConventions.CircuitBreakerCooldownDuration, cooldownDuration.TotalSeconds);
        }

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            tags: tags,
            startTime: now);

        Activity.Current = activity;
        return activity;
    }

    /// <summary>
    /// Create a span for a batch of messages to be cleared
    /// </summary>
    /// <param name="operation">The <see cref="CommandProcessorSpanOperation"/> being performed as part of the Clear Span</param>
    /// <param name="parentActivity">What is the parent <see cref="Activity"/></param>
    /// <param name="messageId">What is the identifier of the message we are trying to clear</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how verbose do we want to be?</param>
    /// <returns></returns>
    public Activity? CreateClearSpan(
        CommandProcessorSpanOperation operation,
        Activity? parentActivity,
        string? messageId = null,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        var spanName = $"{BrighterSemanticConventions.ClearMessages} {operation.ToSpanName()}";
        var kind = ActivityKind.Producer;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName() );
            tags.Add(BrighterSemanticConventions.Operation, CommandProcessorSpanOperation.Clear.ToSpanName());
            if (!string.IsNullOrEmpty(messageId)) tags.Add(BrighterSemanticConventions.MessageId, messageId);
        }
        
        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            startTime: now);
        
        Propogate(parentActivity, activity);
        
        Activity.Current = activity;

        return activity;
        
    }

    /// <summary>
    /// Create a span for an inbox or outbox operation
    /// </summary>
    /// <param name="info">An <see cref="BoxSpanInfo"/> with the attributes of the db operation</param>
    /// <param name="parentActivity">The parent <see cref="Activity"/>, if any, that we should assign to this span</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> that explain how deep should the instrumentation go?</param>
    /// /// <returns>A new span named either db.operation db.name db.sql.table or db.operation db.name if db.sql.table not available </returns>
    public Activity? CreateDbSpan(BoxSpanInfo info, Activity? parentActivity, InstrumentationOptions options)
    {
        var spanName = !string.IsNullOrEmpty(info.dbTable) 
            ? $"{info.dbOperation.ToSpanName()} {info.dbName} {info.dbTable}" : $"{info.dbOperation} {info.dbName}";
        
        var kind = ActivityKind.Client;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options, BrighterSemanticConventions.DbInstrumentationDomain);
        
        if (options.HasFlag(InstrumentationOptions.DatabaseInformation))
        {
            tags.Add(BrighterSemanticConventions.DbOperation, info.dbOperation.ToSpanName());
            tags.Add(BrighterSemanticConventions.DbName, info.dbName);
            tags.Add(BrighterSemanticConventions.DbTable, info.dbTable);
            tags.Add(BrighterSemanticConventions.DbSystem, info.dbSystemName);

            if (!string.IsNullOrEmpty(info.dbStatement))
                tags.Add(BrighterSemanticConventions.DbStatement, info.dbStatement);
            if (!string.IsNullOrEmpty(info.dbInstanceId))
                tags.Add(BrighterSemanticConventions.DbInstanceId, info.dbInstanceId);
            if (!string.IsNullOrEmpty(info.dbUser)) tags.Add(BrighterSemanticConventions.DbUser, info.dbUser);
            if (!string.IsNullOrEmpty(info.networkPeerAddress))
                tags.Add(BrighterSemanticConventions.NetworkPeerAddress, info.networkPeerAddress);
            if (!string.IsNullOrEmpty(info.serverAddress))
                tags.Add(BrighterSemanticConventions.ServerAddress, info.serverAddress);
            if (info.networkPeerPort != 0) tags.Add(BrighterSemanticConventions.NetworkPeerPort, info.networkPeerPort);
            if (info.serverPort != 0) tags.Add(BrighterSemanticConventions.ServerPort, info.serverPort);

            if (info.dbAttributes != null)
                foreach (var pair in info.dbAttributes)
                    tags.Add(pair.Key, pair.Value);
        }

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            startTime: now);
        
        Propogate(parentActivity, activity);
        
        Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// The parent span for the message pump. This is the entry point for the message pump
    /// </summary>
    /// <param name="operation">The <see cref="MessagePumpSpanOperation"/>. This should be Begin or End</param>
    /// <param name="topic">The <see cref="RoutingKey"/> for this span</param>
    /// <param name="messagingSystem">The <see cref="MessagingSystem"/> that we are receiving from</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <returns>A span (or dotnet Activity) for the current request named request.name operation.name</returns>
    public Activity? CreateMessagePumpSpan(
        MessagePumpSpanOperation operation,
        RoutingKey topic,
        MessagingSystem messagingSystem,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        if (operation != MessagePumpSpanOperation.Begin)
            throw new ArgumentOutOfRangeException(nameof(operation), "Operation must be Begin or End");

        var spanName = $"{topic} {operation.ToSpanName()}";
        var kind = ActivityKind.Consumer;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());
        }

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingSystem, messagingSystem.ToMessagingSystemName());
            tags.Add(BrighterSemanticConventions.MessagingDestination, topic);
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName());
        }

        Activity? activity =
            ActivitySource.StartActivity(kind: kind, tags: tags, links: null, startTime: now, name: spanName);

        if (activity is not null)
            Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// When there is a failure during message processing we need to create a span for that message failure
    /// as we don't have a message to derive the span details for
    /// </summary>
    /// <param name="messagePumpException"></param>
    /// <param name="topic">The <see cref="RoutingKey"/> for this span</param>
    /// <param name="operation">The <see cref="MessagingSystem"/> we were trying to perform</param>
    /// <param name="messagingSystem">The <see cref="MessagingSystem"/> that we are receiving from</param>
    /// <param name="options">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <returns>A span (or dotnet Activity) for the current message named topic operation.name</returns>
    public Activity? CreateMessagePumpExceptionSpan(
        Exception messagePumpException,
        RoutingKey topic,
        MessagePumpSpanOperation operation,
        MessagingSystem messagingSystem,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        var spanName = $"{topic} {operation.ToSpanName()}";
        var kind = ActivityKind.Consumer;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation.ToSpanName());
        }

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingSystem, messagingSystem.ToMessagingSystemName());
            tags.Add(BrighterSemanticConventions.MessagingDestination, topic);
            tags.Add(BrighterSemanticConventions.Operation, operation.ToSpanName());
        }

        Activity? activity;
        if (Activity.Current != null)
            activity = ActivitySource.StartActivity(name: spanName, kind: kind, parentContext: Activity.Current.Context, tags: tags, links: null,  now);
        else
            activity = ActivitySource.StartActivity(kind: kind, tags: tags, links: null, startTime: now, name: spanName);
        
        activity?.AddException(messagePumpException);
        activity?.SetStatus(ActivityStatusCode.Error, messagePumpException.Message);
        
        if(activity is not null)
            Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// Create a span that represents Brighter producing a message to a channel
    /// </summary>
    /// <param name="publication">The <see cref="Publication"/> which represents where we are sending the message</param>
    /// <param name="message">The <see cref="Message"/> that we are sending</param>
    /// <param name="parentActivity">The parent <see cref="Activity"/>, if any, that we should assign to this span</param>
    /// <param name="instrumentationOptions"> The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <returns>A new span named channel publish</returns>
    public Activity? CreateProducerSpan(
        Publication publication,
        Message? message,
        Activity? parentActivity,
        InstrumentationOptions instrumentationOptions = InstrumentationOptions.All
    )
    {
        var spanName = $"{publication.Topic} {CommandProcessorSpanOperation.Publish.ToSpanName()}";

        var kind = ActivityKind.Producer;
        var parentId = parentActivity?.Id;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(instrumentationOptions);

        if (instrumentationOptions.HasFlag(InstrumentationOptions.RequestInformation))
        {
            //OTel specification attributes
            tags.Add(BrighterSemanticConventions.MessagingOperationType,
                CommandProcessorSpanOperation.Publish.ToSpanName());

            //cloud events attributes
            tags.Add(BrighterSemanticConventions.CeSource, publication.Source);
            tags.Add(BrighterSemanticConventions.CeVersion, "1.0");
            tags.Add(BrighterSemanticConventions.CeSubject, publication.Subject);
            tags.Add(BrighterSemanticConventions.CeType, publication.Type.Value);
        }

        if (message is not null)
        {
            if(instrumentationOptions.HasFlag(InstrumentationOptions.Messaging))
            {
                //OTel specification attributes
                tags.Add(BrighterSemanticConventions.MessageId, message.Id.Value);
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
                tags.Add(BrighterSemanticConventions.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
                tags.Add(BrighterSemanticConventions.MessagingDestination, publication.Topic);
                tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId,
                    message.Header.PartitionKey.Value);
                tags.Add(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
                tags.Add(BrighterSemanticConventions.MessageHeaders,
                    JsonSerializer.Serialize(message.Header, JsonSerialisationOptions.Options));
                tags.Add(BrighterSemanticConventions.ConversationId, message.Header.CorrelationId.Value);

                //cloud events attributes
                tags.Add(BrighterSemanticConventions.CeMessageId, message.Id.Value);
            }
            if(instrumentationOptions.HasFlag(InstrumentationOptions.RequestBody))
                tags.Add(BrighterSemanticConventions.MessageBody, message.Body.Value);
        }

        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: parentId,
            tags: tags,
            startTime: now);

        Propogate(parentActivity, activity);

        Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// Create a standalone span that represents a broker confirmation (ack/nack) of a previously produced message.
    /// The span links back to the original publish span (via <paramref name="links"/>) rather than nesting under it,
    /// so the publish span is never reopened or mutated. The new span becomes <see cref="Activity.Current"/> so that
    /// work performed inside the confirmation callback (such as the success-branch <c>MarkDispatched</c> database span)
    /// nests beneath it.
    /// </summary>
    /// <remarks>
    /// This method clears <see cref="Activity.Current"/> to force the confirmation span to be a true root and does
    /// NOT restore the prior ambient activity. It is therefore only safe to call from a context whose ambient activity
    /// is owned and disposed by the caller (such as a confirmation callback running on a broker/threadpool thread).
    /// Calling it inline on a thread that owns a meaningful ambient span would silently lose that
    /// <see cref="Activity.Current"/>.
    /// </remarks>
    /// <param name="messageId">The id of the message the broker confirmed; <see cref="Id.Empty"/> records an "unknown" marker</param>
    /// <param name="topic">The wire topic the message was published to, recorded as the messaging destination</param>
    /// <param name="success">True if the broker confirmed persistence; false records the failure as an error outcome</param>
    /// <param name="links">Links to the original publish span, if its context was captured at send time; null when absent</param>
    /// <param name="options">How deep should the instrumentation go?</param>
    /// <returns>The confirmation span, which also becomes <see cref="Activity.Current"/>, or null if the source has no listeners</returns>
    public Activity? CreateConfirmationSpan(
        Id messageId,
        RoutingKey? topic,
        bool success,
        ActivityLink[]? links = null,
        InstrumentationOptions options = InstrumentationOptions.All)
    {
        const string operation = "settle";
        var spanName = $"{topic} {operation}";
        var kind = ActivityKind.Producer;
        var now = _timeProvider.GetUtcNow();

        var tags = GetNewTagsCollection(options);

        if (options.HasFlag(InstrumentationOptions.RequestInformation))
            tags.Add(BrighterSemanticConventions.MessagingOperationType, operation);

        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessageId, Id.IsNullOrEmpty(messageId) ? "unknown" : messageId.Value);
            if (topic is not null)
                tags.Add(BrighterSemanticConventions.MessagingDestination, topic.Value);
        }

        //An ack/nack failure is the outcome this span exists to surface, so we always record it regardless of depth
        if (!success)
            tags.Add(BrighterSemanticConventions.ErrorType, "delivery_failed");

        // The confirmation span must LINK to the publish span, never NEST under it (or any other
        // ambient span). Passing parentId: null is NOT sufficient: with both the string-parentId
        // and the ActivityContext overloads, StartActivity falls back to Activity.Current as the
        // parent whenever it is set (e.g. the InMemory async path flows the publish span into the
        // callback via ExecutionContext). The only reliable way to force a root is to clear the
        // ambient activity for the duration of the call. We do not restore it: this method
        // deliberately makes the confirmation span the new Activity.Current below, so the
        // success-branch MarkDispatched span nests under the confirmation span.
        //
        // We capture no "previous" activity to restore on EndSpan, and that is safe: because the span
        // is a forced root (Parent == null), disposing it while it is Current makes the runtime revert
        // Activity.Current to that null parent — so Current self-clears rather than dangling at the
        // disposed span. Even setting that aside, a disposed confirmation activity cannot leak into
        // unrelated work: every producer raises the callback on a pooled (Task.Run) or dedicated
        // ack/nack thread whose ExecutionContext — and thus the AsyncLocal-backed Activity.Current —
        // is reset before the thread is reused, and the next confirmation re-clears Current here first.
        Activity.Current = null;
        var activity = ActivitySource.StartActivity(
            name: spanName,
            kind: kind,
            parentId: null,
            tags: tags,
            links: links,
            startTime: now);

        if (activity is not null && !success)
            activity.SetStatus(ActivityStatusCode.Error);

        Activity.Current = activity;

        return activity;
    }

    /// <summary>
    /// Ends a span by correctly setting its status and then disposing of it
    /// </summary>
    /// <param name="span">The span to end</param>
    public void EndSpan(Activity? span)
    {
        if (span is null) return;
        var previousActivity = span.GetCustomProperty(PreviousActivityCustomPropertyName) as Activity;
        var shouldRestorePreviousActivity = previousActivity is not null && Activity.Current == span;

        if (span.Status == ActivityStatusCode.Unset && span.GetCustomProperty(BrighterSemanticConventions.CancelledEvent) is null)
            span.SetStatus(ActivityStatusCode.Ok);
        span.SetEndTime(_timeProvider.GetUtcNow().UtcDateTime);
        span.Dispose();

        if (shouldRestorePreviousActivity)
            Activity.Current = previousActivity;
    }

    /// <summary>
    /// Ends a collection of named spans
    /// </summary>
    /// <param name="handlerSpans"></param>
    public void EndSpans(ConcurrentDictionary<string, Activity> handlerSpans)
    {
        if (!handlerSpans.Any()) return;
            
        foreach (var handlerSpan in handlerSpans)
        {
            EndSpan(handlerSpan.Value);
        }
    }

    /// <summary>
    /// Links together a collection of spans
    /// Mainly used with a batch to link siblings to each other
    /// </summary>
    /// <param name="handlerSpans"></param>
    public void LinkSpans(ConcurrentDictionary<string, Activity> handlerSpans)
    {
        if (!handlerSpans.Any()) return;
          
        var handlerNames = handlerSpans.Keys.ToList();
        foreach (var handlerName in handlerNames)
        {
            //var handlerSpan = handlerSpans[handlerName];
            foreach (var hs in handlerSpans)
            {
                if (hs.Key != handlerName)
                {
                    hs.Value.AddLink(new ActivityLink(hs.Value.Context));
                }
            }
        }
    }

    /// <summary>
    /// Create an event to denote that we have passed through an event handler
    /// Will be called by the base RequestHandler class's Handle method; invoked at the end of the user defined Handle
    /// method
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="span">The <see cref="Activity"/> to raise an event for</param>
    /// <param name="handlerName">The name of the handler</param>
    /// <param name="isAsync">Is the handler async?</param>
    /// <param name="options"> The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <param name="isSink">Is this the last handler in the chain?</param>
    public static void WriteHandlerEvent(Activity? span, string handlerName, bool isAsync,
        InstrumentationOptions options, bool isSink = false)
    {
        if (span == null) return;

        var tags = GetNewTagsCollection(options);
        if (options.HasFlag(InstrumentationOptions.Brighter))
        {
            tags.Add(BrighterSemanticConventions.HandlerName, handlerName);
            tags.Add(BrighterSemanticConventions.HandlerType, isAsync ? "async" : "sync");
            tags.Add(BrighterSemanticConventions.IsSink, isSink);
        }
        span.AddEvent(new ActivityEvent(handlerName, DateTimeOffset.UtcNow, tags));
    }

    /// <summary>
    /// Adds an event to a span for each transform/mapper that we pass through in the pipeline
    /// Event is raised before we run the transform
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="message">The <see cref="Message"/> that we want to transform</param>
    /// <param name="publication">The <see cref="Publication"/> that the message is produced to</param>
    /// <param name="span">The <see cref="Activity"/> to add the event to</param>
    /// <param name="mapperName">The name of this mapper</param>
    /// <param name="isAsync">Is this an async pipeline?</param>
    /// <param name="options"> The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <param name="isSink">Is this the mapper, true, or a transform, false?</param>
    public static void WriteMapperEvent(
        Message message, 
        Publication publication, 
        Activity? span, 
        string mapperName,
        bool isAsync,
        InstrumentationOptions options,
        bool isSink = false)
    {
        if (span == null) return;
        
        var tags = GetNewTagsCollection(options);
        
        if (options.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingDestination, publication.Topic);
            tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId, message.Header.PartitionKey.Value);
            tags.Add(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
            tags.Add(BrighterSemanticConventions.MessageHeaders, JsonSerializer.Serialize(message.Header, JsonSerialisationOptions.Options));
            tags.Add(BrighterSemanticConventions.MessageId, message.Id.Value);
        }
        if (options.HasFlag(InstrumentationOptions.RequestBody))
            tags.Add(BrighterSemanticConventions.MessageBody, message.Body.Value);
        if (options.HasFlag(InstrumentationOptions.Brighter))
        {
            tags.Add(BrighterSemanticConventions.MapperName, mapperName);
            tags.Add(BrighterSemanticConventions.MapperType, isAsync ? "async" : "sync");
            tags.Add(BrighterSemanticConventions.IsSink, isSink);
        }

        span.AddEvent(new ActivityEvent(mapperName, DateTimeOffset.UtcNow, tags));
    }

    /// <summary>
    /// Create an event representing the external service bus calling the outbox
    /// This is generic and not specific details from a particular outbox and is thus mostly message properties
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="operation">What <see cref="BoxDbOperation"/> are we performing on the Outbox</param>
    /// <param name="message">What is the <see cref="Message"/> we want to write to the Outbox or have read from the Outbox</param>
    /// <param name="span">What is the parent <see cref="Activity"/> for this event</param>
    /// <param name="isSharedTransaction">Does this from part of a shared transaction with handler code?</param>
    /// <param name="isAsync">Is the handler writing async?</param>
    /// <param name="instrumentationOptions"> <see cref="InstrumentationOptions"/> for how verbose should our instrumentation be</param>
    public static void WriteOutboxEvent(
        BoxDbOperation operation, 
        Message message, 
        Activity? span,
        bool isSharedTransaction, 
        bool isAsync, 
        InstrumentationOptions instrumentationOptions
    ) 
    {
        if (span == null) return;
        
        var outBoxType = isAsync ? "async" : "sync";
        
        var tags = GetNewTagsCollection(instrumentationOptions);
            
        if (instrumentationOptions.HasFlag(InstrumentationOptions.Brighter))
        {   
            tags.Add(BrighterSemanticConventions.OutboxSharedTransaction, isSharedTransaction);
            tags.Add(BrighterSemanticConventions.OutboxType, outBoxType);
        }
        if(instrumentationOptions.HasFlag(InstrumentationOptions.RequestBody))
            tags.Add(BrighterSemanticConventions.MessageBody, message.Body.Value);
        if (instrumentationOptions.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessageId, message.Id.Value);
            tags.Add(BrighterSemanticConventions.MessagingDestination, message.Header.Topic);
            tags.Add(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
            tags.Add(BrighterSemanticConventions.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
            tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId, message.Header.PartitionKey.Value);
            tags.Add(BrighterSemanticConventions.MessageHeaders, JsonSerializer.Serialize(message.Header));
        }

        span.AddEvent(new ActivityEvent(operation.ToSpanName(), DateTimeOffset.UtcNow, tags));
 
    }

    /// <summary>
    /// Create an event representing the external service bus calling the outbox
    /// This is generic and not specific details from a particular outbox and is thus mostly message properties
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="operation">What <see cref="BoxDbOperation"/> are we performing on the group of messages</param>
    /// <param name="messages">The set of <see cref="Message"/>s we want to record the event for</param>
    /// <param name="span">The <see cref="Activity"/> we are adding the <see cref="ActivityEvent"/> to</param>
    /// <param name="isSharedTransaction">Are we using a shared transaction with the application to write to the Outbox</param>
    /// <param name="isAsync">Is this an async operation</param>
    /// <param name="instrumentationOptions">What <see cref="InstrumentationOptions"/> have we set to control verbosity</param>
    public static void WriteOutboxEvent(
        BoxDbOperation operation, 
        IEnumerable<Message> messages, 
        Activity? span, 
        bool isSharedTransaction, 
        bool isAsync, 
        InstrumentationOptions instrumentationOptions)
    {
        if (span == null) return;
        
        foreach (var message in messages)
            WriteOutboxEvent(operation, message, span, isSharedTransaction, isAsync, instrumentationOptions); 
    }

    /// <summary>
    /// Writes a producer event to the current span
    /// This is generic and requires details of the message and the transport (messaging system)
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="span">The owning <see cref="Activity"/> to which we will write the event; nothing written if null</param>
    /// <param name="messagingSystem">Which <see cref="MessagingSystem"/> is the producer</param>
    /// <param name="message">The <see cref="Message"/> being produced</param>
    /// <param name="instrumentationOptions">What <see cref="InstrumentationOptions"/> have we set to control verbosity</param>
    public static void WriteProducerEvent(Activity? span, MessagingSystem messagingSystem, Message message, InstrumentationOptions instrumentationOptions)
    {
        WriteProducerEvent(span, messagingSystem.ToMessagingSystemName(), message, instrumentationOptions);
    }
    
    /// <summary>
    /// Writes a producer event to the current span
    /// This is generic and requires details of the message and the transport (messaging system)
    /// NOTE: Events are static, as we only need the instance state to create an activity
    /// </summary>
    /// <param name="span">The owning <see cref="Activity"/> to which we will write the event; nothing written if null</param>
    /// <param name="messagingSystem">Which <see cref="MessagingSystem"/> is the producer</param>
    /// <param name="message">The <see cref="Message"/> being produced</param>
    /// <param name="instrumentationOptions">What <see cref="InstrumentationOptions"/> have we set to control verbosity</param>
    public static void WriteProducerEvent(Activity? span, string messagingSystem, Message message,InstrumentationOptions instrumentationOptions)
    {
        if (span == null) return;

        var tags = GetNewTagsCollection(instrumentationOptions);

        if (instrumentationOptions.HasFlag(InstrumentationOptions.Messaging))
        {
            tags.Add(BrighterSemanticConventions.MessagingOperationType, CommandProcessorSpanOperation.Publish.ToSpanName());
            tags.Add(BrighterSemanticConventions.MessagingSystem, messagingSystem);
            tags.Add(BrighterSemanticConventions.MessagingDestination, message.Header.Topic);
            tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId, message.Header.PartitionKey.Value);
            tags.Add(BrighterSemanticConventions.MessageId, message.Id.Value);
            tags.Add(BrighterSemanticConventions.MessageHeaders,
                JsonSerializer.Serialize(message.Header, JsonSerialisationOptions.Options));
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
            tags.Add(BrighterSemanticConventions.MessageType, message.Header.MessageType.ToString());
#pragma warning restore CS0618
            tags.Add(BrighterSemanticConventions.MessageBodySize, message.Body.Memory.Length);
            tags.Add(BrighterSemanticConventions.ConversationId, message.Header.CorrelationId.Value);
        }
        if (instrumentationOptions.HasFlag(InstrumentationOptions.RequestBody))
            tags.Add(BrighterSemanticConventions.MessageBody, message.Body.Value);
        if (instrumentationOptions.HasFlag(InstrumentationOptions.RequestInformation))
        {
            tags.Add(BrighterSemanticConventions.CeMessageId, message.Id.Value);
            tags.Add(BrighterSemanticConventions.CeSource, message.Header.Source);
            tags.Add(BrighterSemanticConventions.CeVersion, "1.0");
            tags.Add(BrighterSemanticConventions.CeSubject, message.Header.Subject);
            tags.Add(BrighterSemanticConventions.CeType, message.Header.Type.Value);
        }

        span.AddEvent(new ActivityEvent($"{message.Header.Topic} {CommandProcessorSpanOperation.Publish.ToSpanName()}", DateTimeOffset.UtcNow, tags));

        new TextContextPropogator().PropogateContext(span.Context, message);
    }

    private static void Propogate(Activity? parentActivity, Activity? activity)
    {
        PropogateTraceString(parentActivity, activity);
        PropogateBaggage(parentActivity, activity);
    }

    private Activity? StartConsumerActivity(
        string spanName,
        ActivityKind kind,
        string? parentId,
        ActivityTagsCollection tags,
        DateTimeOffset startTime)
    {
        if (!string.IsNullOrEmpty(parentId))
        {
            // The span is a child of the producer's trace, but the message pump that drove this consume
            // is not its temporal parent, so associate the pump with a link rather than parent/child.
            return ActivitySource.StartActivity(
                name: spanName,
                kind: kind,
                parentId: parentId,
                tags: tags,
                links: GetMessagePumpLinks(Activity.Current),
                startTime: startTime);
        }

        return StartRootActivity(spanName, kind, tags, startTime);
    }

    private Activity? StartRootActivity(
        string spanName,
        ActivityKind kind,
        ActivityTagsCollection tags,
        DateTimeOffset startTime)
    {
        var current = Activity.Current;
        Activity? activity;

        try
        {
            // ActivitySource treats a null parentId as "use Activity.Current", so suppress the ambient span to create a root.
            Activity.Current = null;
            // Link the suppressed ambient span (the message pump) so the root span stays associated with it.
            activity = ActivitySource.StartActivity(
                name: spanName,
                kind: kind,
                parentId: null,
                tags: tags,
                links: GetMessagePumpLinks(current),
                startTime: startTime);
        }
        finally
        {
            Activity.Current = current;
        }

        if (current is not null && activity is not null)
            activity.SetCustomProperty(PreviousActivityCustomPropertyName, current);

        return activity;
    }

    /// <summary>
    /// Builds the set of links used to associate a consumer span with the ambient message pump span.
    /// </summary>
    /// <remarks>
    /// The message pump drives each consume/process iteration but is not its temporal parent, so the
    /// relationship is expressed as an <see cref="ActivityLink"/> (per the OTel messaging semantic
    /// conventions) rather than parent/child. This keeps the spans' durations measurable independently
    /// while still correlating them. Returns <c>null</c> when no pump span is active.
    /// </remarks>
    /// <param name="messagePump">The ambient message pump <see cref="Activity"/>, if any.</param>
    /// <returns>A single-element link collection to the pump's context, or <c>null</c> when none is active.</returns>
    private static IEnumerable<ActivityLink>? GetMessagePumpLinks(Activity? messagePump)
        => messagePump is not null ? new[] { new ActivityLink(messagePump.Context) } : null;
    
    private static void PropogateTraceString(Activity? parentActivity, Activity? activity)
    {
        if (activity == null)
            return ;

        if (parentActivity != null && !string.IsNullOrEmpty(parentActivity.TraceStateString))
            activity.TraceStateString = parentActivity.TraceStateString;
    }

    private static void PropogateBaggage(Activity? parentActivity, Activity? activity)
    {
        if (activity == null)
            return;

        if (parentActivity != null && parentActivity.Baggage.Any())
        {
            foreach (var baggageItem in parentActivity.Baggage)
                activity.SetBaggage(baggageItem.Key, baggageItem.Value);
        }
    }

    private static ActivityTagsCollection GetNewTagsCollection(InstrumentationOptions instrumentationOptions, string domain =BrighterSemanticConventions.MessagingInstrumentationDomain)
    {
        var tags = new ActivityTagsCollection();
        
        if(instrumentationOptions != InstrumentationOptions.None)
            tags.Add(BrighterSemanticConventions.InstrumentationDomain, domain);
        
        return tags;
    }
}

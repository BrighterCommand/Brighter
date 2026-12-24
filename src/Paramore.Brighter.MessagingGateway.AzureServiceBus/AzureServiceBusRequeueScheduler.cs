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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.MessagingGateway.AzureServiceBus.AzureServiceBusWrappers;
using Paramore.Brighter.MessagingGateway.AzureServiceBus.ClientProvider;
using Paramore.Brighter.Tasks;
using Paramore.Brighter.Observability;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using Paramore.Brighter.Logging;
using Paramore.Brighter.JsonConverters;

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus;

/// <summary>
/// Schedules retries directly on a queue using Azure Service Bus native scheduling.
/// </summary>
/// <remarks>
/// The destination queue must already exist in the client's namespace. No administration requests
/// are made. A retry gets a distinct, deterministic delivery ID and retains its first ID in
/// <see cref="Message.OriginalMessageIdHeaderName"/>. The caller owns the client and settles the
/// original delivery after scheduling succeeds. A sender is held per queue and reused across
/// retries, so a requeue does not reopen and re-authorise a send link; the senders are closed when
/// the scheduler is disposed.
/// </remarks>
public sealed partial class AzureServiceBusRequeueScheduler : IAmAMessageRequeueSchedulerAsync, IAmAMessageRequeueSchedulerSync,
    IAmAnAzureServiceBusRequeueSchedulerFactory, IDisposable, IAsyncDisposable
{
    private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<AzureServiceBusRequeueScheduler>();
    internal AzureServiceBusPublication? Publication { get; set; }

    private readonly IServiceBusSenderProvider _senderProvider;
    private readonly TimeProvider _timeProvider;
    private readonly InstrumentationOptions _instrumentationOptions;
    private readonly ConcurrentDictionary<string, IServiceBusSenderWrapper> _senders = new();
    //an int rather than a bool so both Dispose paths can claim disposal with a single atomic exchange
    private int _disposed;

    /// <summary>Creates a native queue retry scheduler for the supplied client.</summary>
    /// <param name="clientProvider">The provider for the consuming broker's client.</param>
    /// <param name="timeProvider">The clock used to calculate delivery times; defaults to the system clock.</param>
    /// <param name="senderOptions">Options used when creating queue senders.</param>
    /// <param name="instrumentationOptions">The verbosity of retry telemetry.</param>
    /// <remarks>The creator owns the scheduler and must dispose it to close the senders it holds.</remarks>
    public AzureServiceBusRequeueScheduler(IServiceBusClientProvider clientProvider,
        TimeProvider? timeProvider = null, ServiceBusSenderOptions? senderOptions = null,
        InstrumentationOptions instrumentationOptions = InstrumentationOptions.All)
        : this(new ServiceBusSenderProvider(clientProvider, senderOptions), timeProvider ?? TimeProvider.System, instrumentationOptions)
    {
    }

    /// <summary>Creates a scheduler over an existing sender provider.</summary>
    /// <param name="senderProvider">The provider that creates the queue senders the scheduler reuses.</param>
    /// <param name="timeProvider">The clock used to calculate delivery times.</param>
    /// <param name="instrumentationOptions">The verbosity of retry telemetry.</param>
    /// <remarks>The creator owns the scheduler and must dispose it to close the senders it holds.</remarks>
    public AzureServiceBusRequeueScheduler(IServiceBusSenderProvider senderProvider, TimeProvider timeProvider,
        InstrumentationOptions instrumentationOptions)
    {
        _senderProvider = senderProvider;
        _timeProvider = timeProvider;
        _instrumentationOptions = instrumentationOptions;
    }

    /// <inheritdoc />
    public IAmAMessageScheduler CreateRequeueScheduler(AzureServiceBusPublication publication)
        => new AzureServiceBusRequeueScheduler(_senderProvider, _timeProvider, _instrumentationOptions)
        {
            Publication = publication ?? throw new ArgumentNullException(nameof(publication))
        };

    /// <inheritdoc />
    public async Task RequeueAsync(Message message, ChannelName destination, TimeSpan delay,
        CancellationToken cancellationToken = default)
    {
        if (message is null)
            throw new ArgumentNullException(nameof(message));
        if (destination is null || !AzureServiceBusQueuePath.IsValid(destination.Value))
            throw new ArgumentException("A queue name in the scheduler's namespace is required.", nameof(destination));
        if (delay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "The retry delay cannot be negative.");
        cancellationToken.ThrowIfCancellationRequested();

        var outgoing = CopyForRetry(message);
        var originalId = message.Header.Bag.TryGetValue(Message.OriginalMessageIdHeaderName, out var original)
            && !string.IsNullOrEmpty(original?.ToString()) ? original!.ToString()! : message.Id.Value;
        // A repeated scheduling call for the same delivery must not bypass broker duplicate detection.
        using var hash = SHA256.Create();
        var identity = JsonSerializer.Serialize(new[]
        {
            message.Id.Value, destination.Value,
            message.Header.HandledCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
        var retryId = "brighter-retry-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "");
        var cloudEventId =
            message.Header.Bag.TryGetValue(ASBConstants.CloudEventsId, out var eventId)
            && !string.IsNullOrEmpty(eventId?.ToString()) ? eventId!.ToString()! : originalId;
        WriteRetryTelemetry(outgoing, destination, retryId, cloudEventId);
        var retry = AzureServiceBusMessagePublisher.ConvertToServiceBusMessage(outgoing, Publication, requeue: true);
        retry.MessageId = retryId;
        retry.ApplicationProperties[Message.OriginalMessageIdHeaderName] = originalId;
        retry.ApplicationProperties[ASBConstants.CloudEventsId] = cloudEventId;

        var retrySender = await GetSenderAsync(destination.Value).ConfigureAwait(false);
        try
        {
            await retrySender.ScheduleMessageAsync(retry, _timeProvider.GetUtcNow().Add(delay), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            Log.SchedulingFailed(s_logger, error, destination.Value);
            throw new ChannelFailureException("Error scheduling a retry on the broker, see inner exception for details", error);
        }
    }

    /// <summary>
    /// Returns the sender held for the destination, creating it on a miss.
    /// </summary>
    private async Task<IServiceBusSenderWrapper> GetSenderAsync(string destination)
    {
        if (_senders.TryGetValue(destination, out var cachedSender))
        {
            if (!cachedSender.IsClosed) return cachedSender;
            EvictSender(destination, cachedSender);
        }

        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(AzureServiceBusRequeueScheduler));

        var createdSender = CreateSender(destination);
        var sender = _senders.GetOrAdd(destination, createdSender);
        if (!ReferenceEquals(sender, createdSender))
            //the sender we created lost the race: close ours, but a failure here must not fail a
            //retry that already has a usable cached sender
            await CloseSenderQuietlyAsync(createdSender, destination).ConfigureAwait(false);

        if (Volatile.Read(ref _disposed) != 0)
        {
            //disposed while we were creating a sender: its cache entry was added after the close pass
            //ran, so nothing else will ever close it
            if (_senders.TryRemove(destination, out var strandedSender))
                await CloseSenderQuietlyAsync(strandedSender, destination).ConfigureAwait(false);

            throw new ObjectDisposedException(nameof(AzureServiceBusRequeueScheduler));
        }

        return sender;
    }

    // Removes the entry only while it still holds this sender: TryRemove by key could drop, and so
    // strand, the open replacement that a concurrent retry has just cached.
    private void EvictSender(string destination, IServiceBusSenderWrapper closedSender)
        => ((ICollection<KeyValuePair<string, IServiceBusSenderWrapper>>)_senders)
            .Remove(new KeyValuePair<string, IServiceBusSenderWrapper>(destination, closedSender));

    /// <summary>
    /// Create the sender for the destination, reporting a provider failure the same way a failed
    /// schedule is reported so the caller keeps the original delivery.
    /// </summary>
    private IServiceBusSenderWrapper CreateSender(string destination)
    {
        try
        {
            return _senderProvider.Get(destination);
        }
        catch (Exception error)
        {
            Log.SchedulingFailed(s_logger, error, destination);
            throw new ChannelFailureException("Error scheduling a retry on the broker, see inner exception for details", error);
        }
    }

    /// <summary>Closes every sender held for reuse.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_senders.IsEmpty) return;

        BrighterAsyncContext.Run(CloseCachedSendersAsync);
    }

    /// <summary>Closes every sender held for reuse.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        await CloseCachedSendersAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Close and remove every cached sender, whether or not closing one of them fails.
    /// </summary>
    private async Task CloseCachedSendersAsync()
    {
        //TryRemove first, so a sender cannot be closed twice and a concurrent retry cannot add one
        //that nothing will ever close
        foreach (var destination in _senders.Keys)
        {
            if (!_senders.TryRemove(destination, out var sender)) continue;

            await CloseSenderQuietlyAsync(sender, destination).ConfigureAwait(false);
        }
    }

    private async Task CloseSenderQuietlyAsync(IServiceBusSenderWrapper sender, string destination)
    {
        try
        {
            await sender.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            //closing a sender must never hide a scheduling failure, undo an accepted retry, or strand
            //the senders that follow it
            Log.ClosingSenderFailed(s_logger, error, destination);
        }
    }

    private void WriteRetryTelemetry(Message outgoing, ChannelName destination, string retryId, string cloudEventId)
    {
        var activity = Activity.Current;
        if (activity is null) return;

        try
        {
            var tags = new ActivityTagsCollection();
            if (_instrumentationOptions != InstrumentationOptions.None)
                tags.Add(BrighterSemanticConventions.InstrumentationDomain, BrighterSemanticConventions.MessagingInstrumentationDomain);
            if (_instrumentationOptions.HasFlag(InstrumentationOptions.Messaging))
            {
                tags.Add(BrighterSemanticConventions.MessagingOperationType, CommandProcessorSpanOperation.Publish.ToSpanName());
                tags.Add(BrighterSemanticConventions.MessagingSystem, "azure_service_bus");
                tags.Add(BrighterSemanticConventions.MessagingDestination, destination.Value);
                tags.Add(BrighterSemanticConventions.MessagingDestinationPartitionId, outgoing.Header.PartitionKey.Value);
                tags.Add(BrighterSemanticConventions.MessageId, retryId);
                tags.Add(BrighterSemanticConventions.MessageHeaders,
                    JsonSerializer.Serialize(outgoing.Header, JsonSerialisationOptions.Options));
#pragma warning disable CS0618 // Preserve the legacy message type in telemetry.
                tags.Add(BrighterSemanticConventions.MessageType, outgoing.Header.MessageType.ToString());
#pragma warning restore CS0618
                tags.Add(BrighterSemanticConventions.MessageBodySize, outgoing.Body.Memory.Length);
                tags.Add(BrighterSemanticConventions.ConversationId, outgoing.Header.CorrelationId.Value);
            }
            if (_instrumentationOptions.HasFlag(InstrumentationOptions.RequestBody))
                tags.Add(BrighterSemanticConventions.MessageBody, outgoing.Body.Value);
            if (_instrumentationOptions.HasFlag(InstrumentationOptions.RequestInformation))
            {
                tags.Add(BrighterSemanticConventions.CeMessageId, cloudEventId);
                tags.Add(BrighterSemanticConventions.CeSource, outgoing.Header.Source);
                tags.Add(BrighterSemanticConventions.CeVersion, outgoing.Header.SpecVersion);
                tags.Add(BrighterSemanticConventions.CeSubject, outgoing.Header.Subject);
                tags.Add(BrighterSemanticConventions.CeType, outgoing.Header.Type.Value);
            }
            activity.AddEvent(new ActivityEvent($"{destination.Value} {CommandProcessorSpanOperation.Publish.ToSpanName()}",
                DateTimeOffset.UtcNow, tags));
        }
        catch (Exception error)
        {
            Log.TelemetryFailed(s_logger, error);
        }
        PropagateRetryContext(activity, outgoing);
    }

    private static void PropagateRetryContext(Activity activity, Message outgoing)
    {
        try
        {
            Propagators.DefaultTextMapPropagator.Inject(
                new PropagationContext(activity.Context, OpenTelemetry.Baggage.Current), outgoing, SetRetryContextHeader);
        }
        catch (Exception error)
        {
            Log.TracePropagationFailed(s_logger, error);
        }
    }

    private static void SetRetryContextHeader(Message outgoing, string key, string? value)
    {
        try
        {
            Message.PropogateContext(outgoing, key, value);
        }
        catch (Exception error)
        {
            // Rejecting optional baggage must not prevent the remaining trace headers from propagating.
            Log.TraceHeaderFailed(s_logger, error, key);
        }
    }

    private static Message CopyForRetry(Message message)
    {
        var header = message.Header;
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
        var copy = new MessageHeader(header.MessageId, header.Topic, header.MessageType,
#pragma warning restore CS0618
            source: header.Source, type: header.Type, timeStamp: header.TimeStamp,
            correlationId: header.CorrelationId, replyTo: header.ReplyTo, contentType: header.ContentType,
            partitionKey: header.PartitionKey, dataSchema: header.DataSchema, subject: header.Subject,
            handledCount: header.HandledCount, workflowId: header.WorkflowId, jobId: header.JobId,
            delayed: header.Delayed, traceParent: header.TraceParent, traceState: header.TraceState)
        {
            DataRef = header.DataRef,
            SpecVersion = header.SpecVersion
        };
        foreach (var item in header.BagWithoutLocalHeaders())
            copy.Bag.Add(item.Key, item.Value);
        foreach (var item in header.Baggage)
            copy.Baggage.Add(item.Key, item.Value!);
        return new Message(copy, message.Body);
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Failed to record retry telemetry; continuing with trace propagation")]
        public static partial void TelemetryFailed(ILogger logger, Exception error);

        [LoggerMessage(LogLevel.Warning, "Failed to propagate retry trace context; continuing with existing metadata")]
        public static partial void TracePropagationFailed(ILogger logger, Exception error);

        [LoggerMessage(LogLevel.Warning, "Failed to propagate retry trace header {Header}; continuing with existing metadata")]
        public static partial void TraceHeaderFailed(ILogger logger, Exception error, string header);

        [LoggerMessage(LogLevel.Error, "Failed to schedule retry on queue {Queue}")]
        public static partial void SchedulingFailed(ILogger logger, Exception error, string queue);

        [LoggerMessage(LogLevel.Warning, "Failed to close retry sender for queue {Queue}")]
        public static partial void ClosingSenderFailed(ILogger logger, Exception error, string queue);
    }

    /// <inheritdoc />
    public void Requeue(Message message, ChannelName destination, TimeSpan delay)
        => BrighterAsyncContext.Run(() => RequeueAsync(message, destination, delay));
}

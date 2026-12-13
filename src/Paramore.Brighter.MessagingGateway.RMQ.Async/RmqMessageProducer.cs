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

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Tasks;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

/// <summary>
/// Class ClientRequestHandler .
/// The <see cref="RmqMessageProducer"/> is used by a client to talk to a server and abstracts the infrastructure for inter-process communication away from clients.
/// It handles subscription establishment, request sending and error handling
/// </summary>
public partial class RmqMessageProducer : RmqMessageGateway, IAmAMessageProducerSync, IAmAMessageProducerAsync, ISupportPublishConfirmation, ISupportPublishConfirmationAsync, IAmAMessageRequeueSchedulerSync, IAmAMessageRequeueSchedulerAsync
{
    private readonly InstrumentationOptions _instrumentationOptions;
    private readonly ILogger _logger;

    // Used to bound the active-send wait when the user opts out of confirms (timeout=0).
    // Active sends in flight at dispose time should not be aborted: outbox would mark them Dispatched
    // while the broker may not yet have accepted the frame, producing duplicates on the next sweep.
    private const int DefaultActiveSendsShutdownTimeoutMs = 5000;

    private RmqPublication _publication;
    private readonly Lazy<RetryPublisher> _retryPublisher;
    private readonly Dictionary<ulong, PendingConfirmation> _pendingConfirmations = new();
    private readonly object _stateLock = new();
    // The channel our confirm handlers are attached to. The gateway replaces a closed channel in place,
    // so compare by reference, not null, to notice a new channel and move the handlers to it.
    private IChannel? _confirmChannel;
    private readonly int _waitForConfirmsTimeOutInMilliseconds;
    private TaskCompletionSource<bool> _activeSendsCompleted = NewCompletedTaskCompletionSource();
    private TaskCompletionSource<bool> _publisherConfirmationsCompleted = NewCompletedTaskCompletionSource();
    // Producer disposal has confirmation-specific work, so it has its own guard.
    // The base guard separately protects channel and pool cleanup after producer shutdown.
    private int _activeSends;
    private int _disposed;
    // Confirmations whose broker ack has arrived but whose awaited callbacks are still running.
    // Guarded by _stateLock; _publisherConfirmationsCompleted only completes when both the pending
    // dictionary and this counter are drained, so disposal waits for the full confirmation pipeline.
    private int _inFlightConfirmationCallbacks;
    private event Func<PublishConfirmationResult, Task>? _onMessagePublishedAsync;

    /// <summary>
    /// Action taken when a message is published, following receipt of a confirmation from the broker
    /// see https://www.rabbitmq.com/blog/2011/02/10/introducing-publisher-confirms#how-confirms-work for more
    /// </summary>
    public event Action<PublishConfirmationResult>? OnMessagePublished;

    /// <inheritdoc cref="ISupportPublishConfirmationAsync.UseAsyncPublishConfirmation"/>
    bool ISupportPublishConfirmationAsync.UseAsyncPublishConfirmation => true;

    event Func<PublishConfirmationResult, Task> ISupportPublishConfirmationAsync.OnMessagePublishedAsync
    {
        add => _onMessagePublishedAsync += value;
        remove => _onMessagePublishedAsync -= value;
    }

    /// <summary>
    /// The publication configuration for this producer
    /// </summary>
    public Publication Publication
    {
        get { return _publication; }
        set { _publication = (RmqPublication)value ?? throw new ArgumentNullException(nameof(value), "RmqMessageProducer: Publication cannot be null"); }
    }

    /// <summary>
    /// The OTel Span we are writing Producer events too
    /// </summary>
    public Activity? Span { get; set; }

    /// <summary>
    /// The <see cref="IAmAMessageScheduler"/>
    /// </summary>
    public IAmAMessageScheduler? Scheduler { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RmqMessageGateway" /> class.
    /// </summary>
    /// <param name="connection">The subscription information needed to talk to RMQ</param>
    /// <param name="instrumentationOptions"> The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
    /// <param name="loggerFactory">The <see cref="ILoggerFactory"/> used to create a logger.</param>
    /// Make Channels = Create
    public RmqMessageProducer(RmqMessagingGatewayConnection connection, ILoggerFactory loggerFactory, InstrumentationOptions instrumentationOptions = InstrumentationOptions.All)
        : this(connection, new RmqPublication { MakeChannels = OnMissingChannel.Create }, loggerFactory)
    {
        _instrumentationOptions = instrumentationOptions;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RmqMessageGateway" /> class.
    /// </summary>
    /// <param name="connection">The subscription information needed to talk to RMQ</param>
    /// <param name="publication">How should we configure this producer. If not provided use default behaviours:
    ///     Make Channels = Create
    /// </param>
    /// <param name="loggerFactory">The <see cref="ILoggerFactory"/> used to create a logger.</param>
    public RmqMessageProducer(RmqMessagingGatewayConnection connection, RmqPublication? publication, ILoggerFactory loggerFactory)
        : base(connection, loggerFactory)
    {
        _retryPublisher = new Lazy<RetryPublisher>(() => new RetryPublisher(connection, loggerFactory));
        _logger = loggerFactory.CreateBrighterLogger<RmqMessageProducer>();
        _publication = publication ?? new RmqPublication { MakeChannels = OnMissingChannel.Create };
        _waitForConfirmsTimeOutInMilliseconds = _publication.WaitForConfirmsTimeOutInMilliseconds;
    }

    /// <inheritdoc />
    public void Requeue(Message message, ChannelName destination, TimeSpan delay)
        => BrighterAsyncContext.Run(() => RequeueAsync(message, destination, delay));

    /// <inheritdoc />
    public Task RequeueAsync(Message message, ChannelName destination, TimeSpan delay, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var store = Connection.PublishFromOutboxAsync;
        return store != null
            ? store(message, destination, delay, SendAsync, cancellationToken)
            : SendAsync(RmqRetry.Create(message, destination, delay, Connection.RequeueTopologyPrefix), cancellationToken);
    }

    /// <summary>
    /// Sends the specified message.
    /// </summary>
    /// <param name="message">The message.</param>
    public void Send(Message message) => SendWithDelay(message);

    /// <summary>
    /// Send the specified message with specified delay
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="delay">Delay to delivery of the message.</param>
    /// <returns>Task.</returns>
    public void SendWithDelay(Message message, TimeSpan? delay = null) => BrighterAsyncContext.Run(() => SendWithDelayAsync(message, delay, false));

    /// <inheritdoc />
    public Task SendAsync(Message message, CancellationToken cancellationToken = default) => SendWithDelayAsync(message, null, cancellationToken);

    /// <inheritdoc />
    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => SendWithDelayAsync(message, delay, true, cancellationToken);
    
    private async Task SendWithDelayAsync(Message message, TimeSpan? delay, bool useSchedulerAsync, CancellationToken cancellationToken = default)
    {
        // Capture the ambient publish context synchronously, before any await or child activity, so the
        // confirmation raise (ack or nack) can link the settle span back to the producer (S1) span.
        // Activity.Current flows via AsyncLocal, so reading it here is race-free.
        var publishContext = Activity.Current?.Context;

        // BeginSend is intentionally outside the try block; if it rejects a disposed producer, CompleteSend must not run.
        BeginSend();

        // Tracks the publish sequence we have registered for confirmation. Cleared once the publish succeeds
        // (broker takes ownership of the ack) or once we have explicitly removed the orphan in the catch path.
        ulong? pendingDeliveryTag = null;
        PendingConfirmation? pendingConfirmation = null;

        try
        {
            if (Connection.Exchange is null)
                throw new ConfigurationException("RmqMessageProducer: Exchange is not set");
            if (Connection.AmpqUri is null)
                throw new ConfigurationException("RmqMessageProducer: Broker URL is not set");

            if (RmqRetry.IsRetry(message))
            {
                message.Persist = true;
                BrighterTracer.WriteProducerEvent(Span, MessagingSystem.RabbitMQ, message, _instrumentationOptions);
                await _retryPublisher.Value.PublishAsync(message, cancellationToken);
                await NotifyConfirmationAsync(new PublishConfirmationResult(true, message.Id, message.Header.Topic, publishContext));
                return;
            }

            delay ??= TimeSpan.Zero;

            Log.PreparingToSendAsync(_logger, Connection.Exchange.Name);

            await EnsureBrokerAsync(makeExchange: _publication.MakeChannels, cancellationToken: cancellationToken);

            var channel = Channel;
            if (channel is null)
                throw new ChannelFailureException($"RmqMessageProducer: Channel is not set for {_publication.Topic}");
            ListenForConfirmsOnChannel(channel);

            message.Persist = Connection.PersistMessages;

            BrighterTracer.WriteProducerEvent(Span, MessagingSystem.RabbitMQ, message, _instrumentationOptions);

            Log.PublishingMessageAsync(_logger, Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri(), delay.Value.TotalMilliseconds,
                message.Header.Topic.Value, message.Persist, message.Id.Value, message.Body.Value);

            if (delay == TimeSpan.Zero)
            {
                var rmqMessagePublisher = new RmqMessagePublisher(channel, Connection);
                var deliveryTag = await channel.GetNextPublishSequenceNumberAsync(cancellationToken);
                pendingConfirmation = new PendingConfirmation(message.Id, message.Header.Topic, publishContext);
                RecordPendingConfirmation(deliveryTag, pendingConfirmation);
                pendingDeliveryTag = deliveryTag;
                await rmqMessagePublisher.PublishMessageAsync(message, cancellationToken);
                // Publish succeeded; the broker now owns the confirmation and will ack/nack via the handler.
                pendingDeliveryTag = null;
            }
            else if (useSchedulerAsync && Scheduler is IAmAMessageSchedulerAsync schedulerAsync)
            {
                await schedulerAsync.ScheduleAsync(message, delay.Value, cancellationToken);
            }
            else if (!useSchedulerAsync && Scheduler is IAmAMessageSchedulerSync schedulerSync)
            {
                schedulerSync.Schedule(message, delay.Value);
            }
            else
                throw new ConfigurationException("Delayed RabbitMQ publishing requires a compatible message scheduler.");

            Log.PublishedMessageAsync(_logger, Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri(), delay,
                message.Header.Topic.Value, message.Persist, message.Id.Value,
                JsonSerializer.Serialize(message, JsonSerialisationOptions.Options), DateTime.UtcNow);
        }
        catch (IOException io) when (!RmqRetry.IsRetry(message))
        {
            Log.ErrorTalkingToSocketAsync(_logger, io, Connection.AmpqUri!.GetSanitizedUri());
            ClearPendingConfirmations();
            // ClearPendingConfirmations removed the orphan; suppress the per-tag cleanup in finally.
            pendingDeliveryTag = null;
            await ResetConnectionToBrokerAsync(cancellationToken);
            DetachPublisherConfirmHandlers();
            throw new ChannelFailureException("Error talking to the broker, see inner exception for details", io);
        }
        finally
        {
            // Non-IOException failures (broker timeouts, OperationInterruptedException, cancellation) leave
            // the registered tag in flight without a corresponding broker ack — remove it so disposal does
            // not block waiting on a confirmation that will never arrive.
            if (pendingDeliveryTag.HasValue)
                RemoveOwnPendingConfirmation(pendingDeliveryTag.Value, pendingConfirmation!);

            CompleteSend();
        }
    }

    public sealed override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            WaitForActiveSends();
            WaitForPendingPublisherConfirmations();
            DetachPublisherConfirmHandlers();
            BrighterAsyncContext.Run(DisposeChannelAsync);
        }
        finally
        {
            try
            {
                if (_retryPublisher.IsValueCreated)
                    _retryPublisher.Value.Dispose();
            }
            finally
            {
                base.Dispose();
            }
        }
    }

    public sealed override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            await WaitForActiveSendsAsync();
            await WaitForPendingPublisherConfirmationsAsync();
            DetachPublisherConfirmHandlers();
            await DisposeChannelAsync();
        }
        finally
        {
            try
            {
                if (_retryPublisher.IsValueCreated)
                    await _retryPublisher.Value.DisposeAsync();
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }

    private async Task DisposeChannelAsync()
    {
        var channel = Channel;
        // The base class must release the connection even if this channel's cleanup fails.
        Channel = null;
        if (channel is null) return;

        try
        {
            await channel.AbortAsync();
        }
        finally
        {
            await channel.DisposeAsync();
        }
    }

    private void BeginSend()
    {
        lock (_stateLock)
        {
            ThrowIfDisposed();

            if (_activeSends == 0)
                _activeSendsCompleted = NewPendingTaskCompletionSource();

            _activeSends++;
        }
    }

    private void CompleteSend()
    {
        lock (_stateLock)
        {
            _activeSends--;

            if (_activeSends == 0)
                _activeSendsCompleted.TrySetResult(true);
        }
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(RmqMessageProducer));
    }

    private void WaitForActiveSends() => BrighterAsyncContext.Run(WaitForActiveSendsAsync);

    private async Task WaitForActiveSendsAsync()
    {
        Task activeSendsCompleted;

        lock (_stateLock)
        {
            if (_activeSends == 0)
                return;

            activeSendsCompleted = _activeSendsCompleted.Task;
        }

        // Always wait for in-flight sends, even when the user opted out of confirm waits (timeout=0).
        // See DefaultActiveSendsShutdownTimeoutMs comment for rationale.
        var waitMilliseconds = _waitForConfirmsTimeOutInMilliseconds > 0
            ? _waitForConfirmsTimeOutInMilliseconds
            : DefaultActiveSendsShutdownTimeoutMs;

        using var timeoutCancellation = new CancellationTokenSource();
        var timeout = Task.Delay(TimeSpan.FromMilliseconds(waitMilliseconds), timeoutCancellation.Token);
        var completed = await Task.WhenAny(activeSendsCompleted, timeout);

        if (completed == activeSendsCompleted)
        {
            timeoutCancellation.Cancel();
            return;
        }

        int activeSends;
        lock (_stateLock)
        {
            activeSends = _activeSends;
        }

        if (activeSends == 0)
            return;

        Log.FailedToAwaitActiveSends(_logger, activeSends, waitMilliseconds);
    }

    private void WaitForPendingPublisherConfirmations() => BrighterAsyncContext.Run(WaitForPendingPublisherConfirmationsAsync);

    private async Task WaitForPendingPublisherConfirmationsAsync()
    {
        Task publisherConfirmationsCompleted;
        var waitMilliseconds = _waitForConfirmsTimeOutInMilliseconds;

        // _stateLock protects pending confirmations, not Channel. Disposal has already blocked new sends
        // and drained active sends, so the producer send path cannot replace Channel while this snapshot is taken.
        lock (_stateLock)
        {
            // Broker acks need an open channel to arrive; in-flight callbacks (ack received, awaited
            // handler still running) complete regardless of channel state, so wait for those even
            // when the channel has closed.
            var brokerAcksOutstanding = Channel is { IsOpen: true } && _pendingConfirmations.Count > 0;
            if (!brokerAcksOutstanding && _inFlightConfirmationCallbacks == 0)
                return;

            if (waitMilliseconds == 0)
                return;

            publisherConfirmationsCompleted = _publisherConfirmationsCompleted.Task;
        }

        using var timeoutCancellation = new CancellationTokenSource();
        var timeout = Task.Delay(TimeSpan.FromMilliseconds(waitMilliseconds), timeoutCancellation.Token);
        var completed = await Task.WhenAny(publisherConfirmationsCompleted, timeout);

        if (completed == publisherConfirmationsCompleted)
        {
            timeoutCancellation.Cancel();
            return;
        }

        int pendingConfirmations;
        int inFlightCallbacks;
        lock (_stateLock)
        {
            pendingConfirmations = _pendingConfirmations.Count;
            inFlightCallbacks = _inFlightConfirmationCallbacks;
        }

        if (pendingConfirmations > 0)
            Log.FailedToAwaitPublisherConfirms(_logger, pendingConfirmations, waitMilliseconds);

        if (inFlightCallbacks > 0)
            Log.FailedToAwaitConfirmationCallbacks(_logger, inFlightCallbacks, waitMilliseconds);
    }

    // A tag already pending cannot be attributed to either message, so neither is recorded; the Outbox resends both.
    private void RecordPendingConfirmation(ulong deliveryTag, PendingConfirmation confirmation)
    {
        lock (_stateLock)
        {
            // Reset only when the previous drain fully completed; replacing a still-pending source
            // would orphan a waiter that captured the old Task (its completion would never fire).
            if (_publisherConfirmationsCompleted.Task.IsCompleted)
                _publisherConfirmationsCompleted = NewPendingTaskCompletionSource();

            if (_pendingConfirmations.Remove(deliveryTag))
                CompleteConfirmationsIfDrainedLocked();
            else
                _pendingConfirmations.Add(deliveryTag, confirmation);
        }
    }

    private void RemoveOwnPendingConfirmation(ulong deliveryTag, PendingConfirmation confirmation)
    {
        lock (_stateLock)
        {
            if (_pendingConfirmations.TryGetValue(deliveryTag, out var pending) && ReferenceEquals(pending, confirmation))
                _pendingConfirmations.Remove(deliveryTag);

            CompleteConfirmationsIfDrainedLocked();
        }
    }

    private void ClearPendingConfirmations()
    {
        lock (_stateLock)
        {
            _pendingConfirmations.Clear();
            CompleteConfirmationsIfDrainedLocked();
        }
    }

    // Callers must hold _stateLock.
    private void CompleteConfirmationsIfDrainedLocked()
    {
        if (_pendingConfirmations.Count == 0 && _inFlightConfirmationCallbacks == 0)
            _publisherConfirmationsCompleted.TrySetResult(true);
    }

    private void EndConfirmationCallback()
    {
        lock (_stateLock)
        {
            // An unbalanced decrement would drive the count negative and the drain TCS would never
            // complete; assert loudly in debug builds and refuse to go below zero in release.
            Debug.Assert(_inFlightConfirmationCallbacks > 0, "EndConfirmationCallback called without a matching beginCallbacks removal");
            if (_inFlightConfirmationCallbacks > 0)
                _inFlightConfirmationCallbacks--;

            CompleteConfirmationsIfDrainedLocked();
        }
    }

    private IReadOnlyCollection<PendingConfirmation> RemovePendingConfirmations(ulong deliveryTag, bool multiple, bool beginCallbacks)
    {
        lock (_stateLock)
        {
            var deliveryTagsToRemove = new List<ulong>();

            foreach (var pendingDeliveryTag in _pendingConfirmations.Keys)
            {
                if (IsConfirmedBy(pendingDeliveryTag, deliveryTag, multiple))
                    deliveryTagsToRemove.Add(pendingDeliveryTag);
            }

            var confirmations = RemoveConfirmationsLocked(deliveryTagsToRemove);

            // The ack/nack handlers raise a callback per removed confirmation; keep the drain TCS
            // pending until each one calls EndConfirmationCallback. The orphan-cleanup path in
            // SendWithDelayAsync raises no callbacks, so it leaves beginCallbacks false.
            if (beginCallbacks)
                _inFlightConfirmationCallbacks += confirmations.Count;

            CompleteConfirmationsIfDrainedLocked();

            return confirmations;
        }
    }

    private List<PendingConfirmation> RemoveConfirmationsLocked(IEnumerable<ulong> deliveryTagsToRemove)
    {
        var confirmations = new List<PendingConfirmation>();

        foreach (var pendingDeliveryTag in deliveryTagsToRemove)
        {
            // Dictionary.Remove(key, out value) is unavailable on netstandard2.0; use the lookup-then-remove pattern.
            if (_pendingConfirmations.TryGetValue(pendingDeliveryTag, out var confirmation))
            {
                _pendingConfirmations.Remove(pendingDeliveryTag);
                confirmations.Add(confirmation);
            }
        }

        return confirmations;
    }

    private static bool IsConfirmedBy(ulong pendingDeliveryTag, ulong deliveryTag, bool multiple)
        => multiple ? pendingDeliveryTag <= deliveryTag : pendingDeliveryTag == deliveryTag;

    private static TaskCompletionSource<bool> NewCompletedTaskCompletionSource()
    {
        var taskCompletionSource = NewPendingTaskCompletionSource();
        taskCompletionSource.SetResult(true);
        return taskCompletionSource;
    }

    private static TaskCompletionSource<bool> NewPendingTaskCompletionSource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void ListenForConfirmsOnChannel(IChannel channel)
    {
        lock (_stateLock)
        {
            if (ReferenceEquals(channel, _confirmChannel)) return;

            DetachPublisherConfirmHandlers();
            ClearPendingConfirmations();
            channel.BasicAcksAsync += OnPublishSucceeded;
            channel.BasicNacksAsync += OnPublishFailed;
            _confirmChannel = channel;
        }
    }

    private void DetachPublisherConfirmHandlers()
    {
        lock (_stateLock)
        {
            if (_confirmChannel is null) return;

            _confirmChannel.BasicAcksAsync -= OnPublishSucceeded;
            _confirmChannel.BasicNacksAsync -= OnPublishFailed;
            _confirmChannel = null;
        }
    }

    private Task OnPublishFailed(object sender, BasicNackEventArgs e) => SettleConfirmationsAsync(e.DeliveryTag, e.Multiple, success: false);

    private Task OnPublishSucceeded(object sender, BasicAckEventArgs e) => SettleConfirmationsAsync(e.DeliveryTag, e.Multiple, success: true);

    private async Task SettleConfirmationsAsync(ulong deliveryTag, bool multiple, bool success)
    {
        // Raise the whole batch concurrently, then await it: a multiple-ack's callbacks (each an
        // Outbox mark-dispatched) overlap rather than serializing on the channel's ack-dispatch
        // loop, while awaiting the batch preserves backpressure on that loop.
        var raiseTasks = new List<Task>();
        foreach (var confirmation in RemovePendingConfirmations(deliveryTag, multiple, beginCallbacks: true))
        {
            if (success)
                Log.PublishedMessage(_logger, confirmation.MessageId.Value);
            else
                Log.FailedToPublishMessageAsync(_logger, confirmation.MessageId.Value);

            raiseTasks.Add(RaiseConfirmationCallbacksAsync(new PublishConfirmationResult(success, confirmation.MessageId, confirmation.Topic, confirmation.Context)));
        }

        await Task.WhenAll(raiseTasks);
    }

    private async Task RaiseConfirmationCallbacksAsync(PublishConfirmationResult result)
    {
        try
        {
            await NotifyConfirmationAsync(result);
        }
        finally
        {
            EndConfirmationCallback();
        }
    }

    private async Task NotifyConfirmationAsync(PublishConfirmationResult result)
    {
        // A subscriber fault must not abort the other confirmations in the batch or fault the
        // ack-dispatch loop, and the in-flight counter must be released on every path or disposal
        // would hang.
        try
        {
            OnMessagePublished?.Invoke(result);
            await _onMessagePublishedAsync.InvokeAllAsync(result);
        }
        catch (Exception ex)
        {
            Log.ConfirmationCallbackFault(_logger, result.MessageId.Value, ex);
        }
    }

    // The v7 client correlates mandatory returns, nacks and acks for BasicPublishAsync. Keep its
    // sequence space separate from the event-based confirmations of concurrent ordinary sends.
    private sealed class RetryPublisher(RmqMessagingGatewayConnection connection, ILoggerFactory loggerFactory) : RmqMessageGateway(connection, loggerFactory)
    {
        private readonly SemaphoreSlim _publishLock = new(1, 1);

        internal async Task PublishAsync(Message retry, CancellationToken cancellationToken)
        {
            await _publishLock.WaitAsync(cancellationToken);
            try
            {
                await EnsureBrokerAsync(makeExchange: OnMissingChannel.Assume, cancellationToken: cancellationToken);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(Connection.ContinuationTimeout));
                var publisher = new RmqMessagePublisher(Channel!, Connection);
                await publisher.PublishMessageAsync(retry, cancellationToken: deadline.Token, mandatory: true);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ChannelFailureException("RabbitMQ did not confirm routing the retry before the timeout.", ex);
            }
            finally
            {
                _publishLock.Release();
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Debug, "RmqMessageProducer: Preparing  to send message via exchange {ExchangeName}")]
        public static partial void PreparingToSendAsync(ILogger logger, string exchangeName);

        [LoggerMessage(LogLevel.Debug, "RmqMessageProducer: Publishing message to exchange {ExchangeName} on subscription {URL} with a delay of {Delay} and topic {Topic} and persisted {Persist} and id {Id} and body: {Request}")]
        public static partial void PublishingMessageAsync(ILogger logger, string exchangeName, string url, double delay, string topic, bool persist, string id, string request);

        [LoggerMessage(LogLevel.Information, "RmqMessageProducer: Published message to exchange {ExchangeName} on broker {URL} with a delay of {Delay} and topic {Topic} and persisted {Persist} and id {Id} and message: {Request} at {Time}")]
        public static partial void PublishedMessageAsync(ILogger logger, string exchangeName, string url, TimeSpan? delay, string topic, bool persist, string id, string request, DateTime time);

        [LoggerMessage(LogLevel.Error, "RmqMessageProducer: Error talking to the socket on {URL}, resetting subscription")]
        public static partial void ErrorTalkingToSocketAsync(ILogger logger, Exception exception, string url);

        [LoggerMessage(LogLevel.Debug, "Failed to publish message: {MessageId}")]
        public static partial void FailedToPublishMessageAsync(ILogger logger, string messageId);

        [LoggerMessage(LogLevel.Warning, "Failed to await {PendingCount} publisher confirms after {TimeoutMs}ms when shutting down")]
        public static partial void FailedToAwaitPublisherConfirms(ILogger logger, int pendingCount, int timeoutMs);

        [LoggerMessage(LogLevel.Warning, "Failed to await {ActiveSendCount} active sends after {TimeoutMs}ms when shutting down")]
        public static partial void FailedToAwaitActiveSends(ILogger logger, int activeSendCount, int timeoutMs);

        [LoggerMessage(LogLevel.Information, "Published message: {MessageId}")]
        public static partial void PublishedMessage(ILogger logger, string messageId);

        [LoggerMessage(LogLevel.Warning, "Failed to await {CallbackCount} confirmation callbacks after {TimeoutMs}ms when shutting down")]
        public static partial void FailedToAwaitConfirmationCallbacks(ILogger logger, int callbackCount, int timeoutMs);

        [LoggerMessage(LogLevel.Warning, "Confirmation callback for message {MessageId} faulted; remaining confirmations continue")]
        public static partial void ConfirmationCallbackFault(ILogger logger, string messageId, Exception exception);
    }
}

/// <summary>
/// Tracks the data needed to raise an enriched <see cref="PublishConfirmationResult"/> when the broker
/// later acks or nacks a publish. Keyed by the publish sequence number (delivery tag) while the confirmation
/// is in flight. The same entry feeds both the ack (<c>OnPublishSucceeded</c>) and nack (<c>OnPublishFailed</c>)
/// handlers, so the enrichment is identical on success and failure.
/// </summary>
/// <param name="MessageId">The id of the published message.</param>
/// <param name="Topic">The wire topic the message was published to (<c>message.Header.Topic</c>).</param>
/// <param name="Context">The publish span context captured at send time, used to link the settle span; null when no <see cref="Activity"/> was active.</param>
internal sealed record PendingConfirmation(Id MessageId, RoutingKey Topic, ActivityContext? Context);

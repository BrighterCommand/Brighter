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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Tasks;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Paramore.Brighter.MessagingGateway.RMQ.Sync
{
    /// <summary>
    /// Class ClientRequestHandler .
    /// The <see cref="RmqMessageProducer"/> is used by a client to talk to a server and abstracts the infrastructure for inter-process communication away from clients.
    /// It handles subscription establishment, request sending and error handling
    /// <remarks>This version of the consumer supports the RMQ V6 Client and its blocking API. For support of the V7 non-blocking API, please use
    /// the package Paramore.Brighter.MessagingGateway.RMQ.Async. As such, its SendAsync methods do not do true Async. Instead they rely on Run.Thread to mimic
    /// an Async operation.
    /// </remarks>
    /// </summary>
    public partial class RmqMessageProducer : RmqMessageGateway, IAmAMessageProducerSync, IAmAMessageProducerAsync, ISupportPublishConfirmation, ISupportPublishConfirmationAsync, IAmAMessageRequeueSchedulerSync
    {
        private readonly InstrumentationOptions _instrumentationOptions;
        private readonly ILogger _logger;

        static readonly object s_lock = new();
        private RmqPublication _publication;
        private readonly ConcurrentDictionary<ulong, PendingConfirmation> _pendingConfirmations = new ConcurrentDictionary<ulong, PendingConfirmation>();
        // The channel in confirm mode with our handlers on it; the gateway replaces a closed channel with a new instance
        private IModel? _confirmChannel;
        // The highest delivery tag actually published on _confirmChannel; a tag at or below it means the client restarted the sequence
        private ulong _lastPublishedDeliveryTag;
        private readonly int _waitForConfirmsTimeOutInMilliseconds;
        private event Func<PublishConfirmationResult, Task>? _onMessagePublishedAsync;
        // The ack/nack handlers run on the client's connection loop, which must never block on a
        // subscriber, so awaited callbacks run on the queue's single worker, in batches started in ack order
        // (never one thread-pool item per ack). The queue lets Dispose wait for them — including the
        // awaited Outbox mark-dispatched — after WaitForConfirms has drained the broker acks themselves.
        private readonly BatchedCallbackQueue _confirmationCallbacks;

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
        /// <value>A <see cref="RmqPublication"/></value>
        public Publication Publication
        {
            get { return _publication; }
            set { _publication = value as RmqPublication ?? throw new ConfigurationException("Publication must be of type RmqPublication"); }
        }

        /// <summary>
        /// The OTel Span we are writing Producer events too
        /// </summary>
        public Activity? Span { get; set; }

        /// <inheritdoc />
        public IAmAMessageScheduler? Scheduler { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="RmqMessageGateway" /> class.
        /// </summary>
        /// <param name="connection">The subscription information needed to talk to RMQ</param>
        /// <param name="instrumentationOptions">The <see cref="InstrumentationOptions"/> for how deep should the instrumentation go?</param>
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
            _logger = loggerFactory.CreateBrighterLogger<RmqMessageProducer>();
            _publication = publication ?? new RmqPublication { MakeChannels = OnMissingChannel.Create };
            _waitForConfirmsTimeOutInMilliseconds = _publication.WaitForConfirmsTimeOutInMilliseconds;
            // A publication without a topic publishes to many routing keys on its exchange, so report it by the exchange
            var destination = RoutingKey.IsNullOrEmpty(_publication.Topic)
                ? new RoutingKey(connection.Exchange?.Name ?? string.Empty)
                : _publication.Topic!;
            _confirmationCallbacks = new BatchedCallbackQueue(MessagingSystem.RabbitMQ, destination);
        }

        /// <inheritdoc />
        public void Requeue(Message message, ChannelName destination, TimeSpan delay)
        {
            var store = Connection.PublishFromOutbox;
            if (store != null)
                store(message, destination, delay, Send);
            else
                Send(RmqRetry.Create(message, destination, delay, Connection.RequeueTopologyPrefix));
        }

        /// <summary>
        /// Sends the specified message.
        /// </summary>
        /// <param name="message">The message.</param>
        public void Send(Message message)
        {
            SendWithDelay(message);
        }

        /// <summary>
        /// Send the specified message with specified delay
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="delay">Delay to delivery of the message.</param>
        /// <returns>Task.</returns>
        public void SendWithDelay(Message message, TimeSpan? delay = null) => SendWithDelay(message, delay, false);

        private void SendWithDelay(Message message, TimeSpan? delay, bool useSchedulerAsync, CancellationToken cancellationToken = default)
        {
            delay ??= TimeSpan.Zero;

            // Capture the ambient publish context synchronously, before any send work, so the confirmation
            // raise (ack or nack) can link the settle span back to the producer (S1) span. Activity.Current
            // flows via AsyncLocal/ExecutionContext, so it is captured even when SendAsync routes via Task.Run.
            var publishContext = Activity.Current?.Context;
            ulong? pendingDeliveryTag = null;
            TaskCompletionSource<bool>? accepted = RmqRetry.IsRetry(message)
                ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;

            using var cancellation = accepted != null && cancellationToken.CanBeCanceled
                ? cancellationToken.Register(() => accepted.TrySetResult(false))
                : default;
            var publishesOnChannel = accepted != null || delay == TimeSpan.Zero;
            try
            {
                lock (s_lock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EnsureBroker(makeExchange: accepted == null ? _publication.MakeChannels : OnMissingChannel.Assume);
                    //NOTE: EnsureBroker will create a channel if one does not exist
                    Log.PreparingToSend(_logger, Connection.Exchange!.Name);

                    var rmqMessagePublisher = new RmqMessagePublisher(Channel!, Connection);

                    message.Persist = accepted != null || Connection.PersistMessages;
                    SelectConfirmsOnChannel();

                    BrighterTracer.WriteProducerEvent(Span, MessagingSystem.RabbitMQ, message, _instrumentationOptions);

                    Log.PublishingMessage(_logger, Connection.Exchange.Name, Connection.AmpqUri!.GetSanitizedUri(), delay.Value.TotalMilliseconds,
                        message.Header.Topic.Value, message.Persist, message.Id.Value, message.Body.Value);

                    if (publishesOnChannel)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        pendingDeliveryTag = RecordPendingConfirmation(message, publishContext, accepted);
                        rmqMessagePublisher.PublishMessage(message, mandatory: accepted != null,
                            publishSequence: accepted != null ? pendingDeliveryTag : null);
                        _lastPublishedDeliveryTag = pendingDeliveryTag.Value;
                        if (accepted == null)
                            pendingDeliveryTag = null;
                    }
                }

                if (accepted != null)
                    WaitForRetryConfirmation(accepted, cancellationToken);
                else if (!publishesOnChannel)
                    Schedule(message, delay.Value, useSchedulerAsync, cancellationToken);

                Log.PublishedMessage(_logger, Connection.Exchange!.Name, Connection.AmpqUri!.GetSanitizedUri(), delay,
                    message.Header.Topic.Value, message.Persist, message.Id.Value,
                    JsonSerializer.Serialize(message, JsonSerialisationOptions.Options), DateTime.UtcNow);
            }
            catch (IOException io)
            {
                Log.ErrorTalkingToSocket(_logger, io, Connection.AmpqUri!.GetSanitizedUri());
                DetachConfirms();
                // The new channel numbers its delivery tags from 1 again, so its acks must not settle the old channel's
                _pendingConfirmations.Clear();
                ResetConnectionToBroker();
                throw new ChannelFailureException("Error talking to the broker, see inner exception for details", io);
            }
            finally
            {
                // A Send that failed before publishing never takes the tag, so the next message would collide with this entry
                if (pendingDeliveryTag.HasValue && _pendingConfirmations.TryGetValue(pendingDeliveryTag.Value, out var own)
                    && own.Accepted == accepted && own.MessageId == message.Id)
                    ((ICollection<KeyValuePair<ulong, PendingConfirmation>>)_pendingConfirmations)
                        .Remove(new KeyValuePair<ulong, PendingConfirmation>(pendingDeliveryTag.Value, own));
            }
        }

        private void WaitForRetryConfirmation(TaskCompletionSource<bool> accepted, CancellationToken cancellationToken)
        {
            if (!accepted.Task.Wait(TimeSpan.FromSeconds(Connection.ContinuationTimeout)))
                accepted.TrySetResult(false);
            if (accepted.Task.Result)
                return;

            cancellationToken.ThrowIfCancellationRequested();
            throw new ChannelFailureException("RabbitMQ did not confirm routing the retry.");
        }

        private void Schedule(Message message, TimeSpan delay, bool useSchedulerAsync, CancellationToken cancellationToken)
        {
            if (useSchedulerAsync && Scheduler is IAmAMessageSchedulerAsync asyncScheduler)
                BrighterAsyncContext.Run(() => asyncScheduler.ScheduleAsync(message, delay, cancellationToken));
            else if (Scheduler is IAmAMessageSchedulerSync syncScheduler)
                syncScheduler.Schedule(message, delay);
            else
                throw new ConfigurationException("Delayed RabbitMQ publishing requires a compatible message scheduler.");
        }

        /// <inheritdoc />
        public Task SendAsync(Message message, CancellationToken cancellationToken = default)
            => SendWithDelayAsync(message, null, cancellationToken);

        /// <inheritdoc />
        public async Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        {
            await Task.Run(() => SendWithDelay(message, delay, useSchedulerAsync: true, cancellationToken), cancellationToken);
        }

        public sealed override void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        public ValueTask DisposeAsync()
        {
            // The sync client has no async teardown, so dispose runs synchronously here; returning
            // default gives the caller a completed ValueTask. (Previously this returned a
            // TaskCompletionSource task that was never completed, so awaiting it hung forever.)
            Dispose(true);
            GC.SuppressFinalize(this);
            return default;
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                {
                    if (Channel != null && Channel.IsOpen && ReferenceEquals(Channel, _confirmChannel))
                    {
                        //In the event this fails, then consequence is not marked as sent in outbox
                        //As we are disposing, just let that happen
                        Channel.WaitForConfirms(TimeSpan.FromMilliseconds(_waitForConfirmsTimeOutInMilliseconds), out bool timedOut);
                        if (timedOut)
                            Log.FailedToAwaitPublisherConfirms(_logger);
                    }

                    // WaitForConfirms drains the broker acks; the callbacks those acks spawned (including
                    // the awaited Outbox mark-dispatched) run on worker tasks, so wait for them too.
                    WaitForConfirmationCallbacks();
                    _confirmationCallbacks.Complete();
                }
            }
            finally
            {
                try
                {
                    // Detach while the channel is still alive, even if waiting failed; base.Dispose disposes it
                    if (disposing) DetachConfirms();
                }
                finally
                {
                    base.Dispose(disposing);
                }
            }
        }

        // Confirm mode, and the handlers, are set up once per channel, not once per Send
        private void SelectConfirmsOnChannel()
        {
            if (ReferenceEquals(Channel, _confirmChannel)) return;

            DetachConfirms();
            // The gateway replaced a closed channel without an IOException; the new one numbers its delivery tags
            // from 1 again, so its acks must not settle the old channel's messages
            _pendingConfirmations.Clear();
            _lastPublishedDeliveryTag = 0;
            Channel!.ConfirmSelect();
            Channel.BasicAcks += OnPublishSucceeded;
            Channel.BasicNacks += OnPublishFailed;
            Channel.BasicReturn += OnPublishReturned;
            _confirmChannel = Channel;
        }

        private ulong RecordPendingConfirmation(Message message, ActivityContext? publishContext, TaskCompletionSource<bool>? accepted)
        {
            var deliveryTag = Channel!.NextPublishSeqNo;
            ClearPendingConfirmationsIfTagsRestarted(deliveryTag);
            if (!_pendingConfirmations.TryAdd(deliveryTag, new PendingConfirmation(message.Id, message.Header.Topic, publishContext, accepted)))
                throw new ChannelFailureException($"RabbitMQ publish sequence {deliveryTag} is already pending.");
            return deliveryTag;
        }

        // The client's auto-recovery rebuilds the channel under the same instance and restarts its delivery tags at 1,
        // so a channel we already track can still begin a new tag sequence without the gateway replacing it
        private void ClearPendingConfirmationsIfTagsRestarted(ulong nextDeliveryTag)
        {
            if (nextDeliveryTag > _lastPublishedDeliveryTag) return;

            _pendingConfirmations.Clear();
        }

        private void DetachConfirms()
        {
            if (_confirmChannel is null) return;

            _confirmChannel.BasicAcks -= OnPublishSucceeded;
            _confirmChannel.BasicNacks -= OnPublishFailed;
            _confirmChannel.BasicReturn -= OnPublishReturned;
            _confirmChannel = null;
        }

        private void OnPublishReturned(object? sender, BasicReturnEventArgs args)
        {
            if (args.BasicProperties.Headers?.TryGetValue(RmqRetry.SEQUENCE_HEADER, out var tag) == true && tag is long sequence)
                SettleConfirmations((ulong)sequence, false, success: false);
        }

        private void OnPublishFailed(object? sender, BasicNackEventArgs e) => SettleConfirmations(e.DeliveryTag, e.Multiple, success: false);

        private void OnPublishSucceeded(object? sender, BasicAckEventArgs e) => SettleConfirmations(e.DeliveryTag, e.Multiple, success: true);

        private void SettleConfirmations(ulong deliveryTag, bool multiple, bool success)
        {
            foreach (var confirmedTag in ConfirmedDeliveryTags(deliveryTag, multiple))
            {
                // Claim before raising, so a tag is settled at most once even if its ack and nack handlers race
                if (_pendingConfirmations.TryRemove(confirmedTag, out PendingConfirmation confirmation))
                {
                    if (confirmation.Accepted is { } accepted && !accepted.TrySetResult(success))
                        continue;
                    RaisePublishConfirmation(new PublishConfirmationResult(success, confirmation.MessageId, confirmation.Topic, confirmation.Context));
                    if (success)
                        Log.PublishedMessageInformation(_logger, confirmation.MessageId.Value);
                    else
                        Log.FailedToPublishMessage(_logger, confirmation.MessageId.Value);
                }
            }
        }

        // The broker may coalesce confirms: with multiple set, one frame settles every tag up to and including its own
        private IEnumerable<ulong> ConfirmedDeliveryTags(ulong deliveryTag, bool multiple)
            => multiple
                ? _pendingConfirmations.Keys.Where(pending => pending <= deliveryTag).OrderBy(pending => pending).ToArray()
                : [deliveryTag];

        private void RaisePublishConfirmation(PublishConfirmationResult result)
        {
            // The sync event stays on the connection loop thread, matching its long-standing behavior. A subscriber
            // that throws must not stop the rest of a coalesced ack from settling.
            try
            {
                OnMessagePublished?.Invoke(result);
            }
            catch (Exception ex)
            {
                Log.ConfirmationCallbackFault(_logger, result.MessageId.Value, ex);
            }

            var handlers = _onMessagePublishedAsync;
            if (handlers is null)
                return;

            // Awaited callbacks must not block the connection loop (WaitForConfirms depends on it to
            // process acks), so they run on the confirmation queue's worker, in batches started in ack order.
            _confirmationCallbacks.Enqueue(async () =>
            {
                try
                {
                    await handlers.InvokeAllAsync(result);
                }
                catch (Exception ex)
                {
                    Log.ConfirmationCallbackFault(_logger, result.MessageId.Value, ex);
                }
            });
        }

        private void WaitForConfirmationCallbacks()
        {
            // Timeout 0 means the user opted out of confirm waits at shutdown; honor that here too.
            if (_waitForConfirmsTimeOutInMilliseconds == 0)
                return;

            if (!_confirmationCallbacks.TryWait(TimeSpan.FromMilliseconds(_waitForConfirmsTimeOutInMilliseconds), out int stillInFlight))
                Log.FailedToAwaitConfirmationCallbacks(_logger, stillInFlight, _waitForConfirmsTimeOutInMilliseconds);
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Debug, "RmqMessageProducer: Preparing to send message via exchange {ExchangeName}")]
            public static partial void PreparingToSend(ILogger logger, string exchangeName);

            [LoggerMessage(LogLevel.Debug, "RmqMessageProducer: Publishing message to exchange {ExchangeName} on subscription {URL} with a delay of {Delay} and topic {Topic} and persisted {Persist} and id {Id} and body: {Request}")]
            public static partial void PublishingMessage(ILogger logger, string exchangeName, string url, double delay, string topic, bool persist, string id, string request);

            [LoggerMessage(LogLevel.Information, "RmqMessageProducer: Published message to exchange {ExchangeName} on broker {URL} with a delay of {Delay} and topic {Topic} and persisted {Persist} and id {Id} and message: {Request} at {Time}")]
            public static partial void PublishedMessage(ILogger logger, string exchangeName, string url, TimeSpan? delay, string topic, bool persist, string id, string request, DateTime time);

            [LoggerMessage(LogLevel.Error, "RmqMessageProducer: Error talking to the socket on {URL}, resetting subscription")]
            public static partial void ErrorTalkingToSocket(ILogger logger, Exception exception, string url);

            [LoggerMessage(LogLevel.Warning, "Failed to await publisher confirms when shutting down!")]
            public static partial void FailedToAwaitPublisherConfirms(ILogger logger);

            [LoggerMessage(LogLevel.Debug, "Failed to publish message: {MessageId}")]
            public static partial void FailedToPublishMessage(ILogger logger, string? messageId);

            [LoggerMessage(LogLevel.Information, "Published message: {MessageId}")]
            public static partial void PublishedMessageInformation(ILogger logger, string? messageId);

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
    /// <param name="Accepted">A native retry caller waiting for the routed confirmation, if applicable.</param>
    internal readonly record struct PendingConfirmation(Id MessageId, RoutingKey Topic, ActivityContext? Context, TaskCompletionSource<bool>? Accepted);
}

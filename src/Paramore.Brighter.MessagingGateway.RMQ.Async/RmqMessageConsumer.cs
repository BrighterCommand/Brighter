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
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Tasks;
using Paramore.Brighter.Observability;
using Polly.CircuitBreaker;
using RabbitMQ.Client.Exceptions;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Async;

/// <summary>
/// Class RmqMessageConsumer.
/// The <see cref="RmqMessageConsumer"/> is used on the server to receive messages from the broker. It abstracts away the details of
/// inter-process communication tasks from the server. It handles subscription establishment, request reception and dispatching,
/// result sending, and error handling.
/// </summary>
public partial class RmqMessageConsumer : RmqMessageGateway, IAmAMessageConsumerSync, IAmAMessageConsumerAsync, IHaveAMessagingSystem
{
    /// <inheritdoc />
    public MessagingSystem MessagingSystem => MessagingSystem.RabbitMQ;

    private readonly ILogger _logger;
    private readonly RmqMessageCreator _messageCreator;

    private readonly ConditionalWeakTable<Message, IChannel> _deliveryChannels = new();
    private PullConsumer? _consumer;
    private int _disposed;
    private RmqMessageProducer? _requeueProducer;
    private volatile bool _requeueProducerInitialized;
    private object? _requeueProducerLock;
    private readonly IAmAMessageScheduler? _scheduler;
    private readonly ChannelName _queueName;
    private readonly RoutingKeys _routingKeys;
    private readonly bool _isDurable;
    private readonly Message _noopMessage = new();
    private readonly string _consumerTag;
    private readonly OnMissingChannel _makeChannels;
    private readonly ushort _batchSize;
    private readonly bool _highAvailability;
    private readonly ChannelName? _deadLetterQueueName;
    private readonly RoutingKey? _deadLetterRoutingKey;
    private readonly bool _hasDlq;
    private readonly TimeSpan? _ttl;
    private readonly int? _maxQueueLength;
    private readonly QueueType _queueType;

    internal RequeueSchedulerMode RetryMode { get; init; }
    internal RoutingKey? InvalidMessageRoutingKey { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RmqMessageGateway" /> class.
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="queueName">The queue name.</param>
    /// <param name="routingKey">The routing key.</param>
    /// <param name="isDurable">Is the queue definition persisted</param>
    /// <param name="highAvailability">Is the queue available on all nodes in a cluster</param>
    /// <param name="batchSize">How many messages to retrieve at one time; ought to be size of channel buffer</param>
    /// <param name="deadLetterQueueName">The dead letter queue</param>
    /// <param name="deadLetterRoutingKey">The routing key for dead letter messages</param>
    /// <param name="ttl">How long before a message on the queue expires. Defaults to infinite</param>
    /// <param name="maxQueueLength">How lare can the buffer grow before we stop accepting new work?</param>
    /// <param name="makeChannels">Should we validate, or create missing channels</param>
    /// <param name="queueType">The type of queue to use - Classic or Quorum; defaults to Classic</param>
    /// <param name="scheduler">Optional scheduler for delayed requeue operations</param>
    /// <param name="loggerFactory">The <see cref="ILoggerFactory"/> used to create a logger.</param>
    public RmqMessageConsumer(
        RmqMessagingGatewayConnection connection,
        ChannelName queueName,
        RoutingKey routingKey,
        bool isDurable,
        ILoggerFactory loggerFactory,
        bool highAvailability = false,
        int batchSize = 1,
        ChannelName? deadLetterQueueName = null,
        RoutingKey? deadLetterRoutingKey = null,
        TimeSpan? ttl = null,
        int? maxQueueLength = null,
        OnMissingChannel makeChannels = OnMissingChannel.Create,
        QueueType queueType = QueueType.Classic,
        IAmAMessageScheduler? scheduler = null)
        : this(connection, queueName, new RoutingKeys(routingKey), isDurable, loggerFactory, highAvailability,
            batchSize, deadLetterQueueName, deadLetterRoutingKey, ttl, maxQueueLength, makeChannels, queueType, scheduler)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RmqMessageGateway" /> class.
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="queueName">The queue name.</param>
    /// <param name="routingKeys">The routing keys.</param>
    /// <param name="isDurable">Is the queue persisted to disk</param>
    /// <param name="highAvailability">Are the queues mirrored across nodes of the cluster</param>
    /// <param name="batchSize">How many messages to retrieve at one time; ought to be size of channel buffer</param>
    /// <param name="deadLetterQueueName">The dead letter queue</param>
    /// <param name="deadLetterRoutingKey">The routing key for dead letter messages</param>
    /// <param name="ttl">How long before a message on the queue expires. Defaults to infinite</param>
    /// <param name="maxQueueLength">The maximum number of messages on the queue before we begin to reject publication of messages</param>
    /// <param name="makeChannels">Should we validate or create missing channels</param>
    /// <param name="queueType">The type of queue to use - Classic or Quorum; defaults to Classic</param>
    /// <param name="scheduler">Optional scheduler for delayed requeue operations</param>
    /// <param name="loggerFactory">The <see cref="ILoggerFactory"/> used to create a logger.</param>
    public RmqMessageConsumer(
        RmqMessagingGatewayConnection connection,
        ChannelName queueName,
        RoutingKeys routingKeys,
        bool isDurable,
        ILoggerFactory loggerFactory,
        bool highAvailability = false,
        int batchSize = 1,
        ChannelName? deadLetterQueueName = null,
        RoutingKey? deadLetterRoutingKey = null,
        TimeSpan? ttl = null,
        int? maxQueueLength = null,
        OnMissingChannel makeChannels = OnMissingChannel.Create,
        QueueType queueType = QueueType.Classic,
        IAmAMessageScheduler? scheduler = null)
        : base(connection, loggerFactory)
    {
        _logger = loggerFactory.CreateBrighterLogger<RmqMessageConsumer>();
        _messageCreator = new RmqMessageCreator(LoggerFactory.CreateBrighterLogger<RmqMessageCreator>());
        _queueName = queueName;
        _routingKeys = routingKeys;
        _isDurable = isDurable;
        _highAvailability = highAvailability;
        _batchSize = Convert.ToUInt16(batchSize);
        _makeChannels = makeChannels;
        _consumerTag = Connection.Name + Uuid.NewAsString();
        _deadLetterQueueName = deadLetterQueueName;
        _deadLetterRoutingKey = deadLetterRoutingKey;
        _hasDlq = !string.IsNullOrEmpty(deadLetterQueueName!) && !string.IsNullOrEmpty(_deadLetterRoutingKey!);
        _ttl = ttl;
        _maxQueueLength = maxQueueLength;
        _queueType = queueType;
        _scheduler = scheduler;
        RetryMode = connection.RequeueScheduler;

        // Validate quorum queue requirements
        if (_queueType == QueueType.Quorum)
        {
            if (!_isDurable)
                throw new ConfigurationException("Quorum queues require durability to be enabled (isDurable must be true)");
            if (_highAvailability)
                throw new ConfigurationException("Quorum queues do not support high availability mirroring (highAvailability must be false)");
        }
    }

    /// <summary>
    /// Acknowledges the specified message.
    /// </summary>
    /// <param name="message">The message.</param>
    public void Acknowledge(Message message) => BrighterAsyncContext.Run(async () => await AcknowledgeAsync(message));

    public async Task AcknowledgeAsync(Message message, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var deliveryTag = message.DeliveryTag;
        try
        {
            var channel = DeliveryChannel(message);
            
            Log.AcknowledgingMessage(_logger, message.Id.Value, deliveryTag);
            await channel.BasicAckAsync(deliveryTag, false, cancellationToken);
        }
        catch (Exception exception)
        {
            Log.ErrorAcknowledgingMessage(_logger, exception, message.Id.Value, deliveryTag);
            throw;
        }
    }

    /// <summary>
    /// Purges the broker queue and locally prefetched messages, preserving deliveries already returned to the caller.
    /// </summary>
    public void Purge() => BrighterAsyncContext.Run(() => PurgeAsync());

    /// <summary>
    /// Purges the broker queue and locally prefetched messages, preserving deliveries already returned to the caller.
    /// </summary>
    /// <param name="cancellationToken">Cancels the purge operation.</param>
    /// <returns>A task that completes after consumption has resumed.</returns>
    /// <remarks>Stopping and restarting broker delivery completes even if cancellation is requested during those steps.</remarks>
    public async Task PurgeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        try
        {
            await EnsureChannelAsync(cancellationToken);

            if (Channel is null)
                throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");

            Log.PurgingChannel(_logger, _queueName.Value);
            cancellationToken.ThrowIfCancellationRequested();
            if (_consumer != null)
            {
                await _consumer.stopForPurgeAsync(_consumerTag);
            }

            try
            {
                await Channel.QueuePurgeAsync(_queueName.Value, cancellationToken);
            }
            catch (OperationInterruptedException operationInterruptedException)
            {
                if (operationInterruptedException.ShutdownReason?.ReplyCode == 404)
                {
                    return;
                }

                throw;
            }
            finally
            {
                if (Channel.IsOpen)
                {
                    await CreateConsumerAsync(CancellationToken.None);
                }
            }
        }
        catch (Exception exception)
        {
            Log.ErrorPurgingChannel(_logger, exception, _queueName.Value);
            throw;
        }
    }

    /// <summary>
    /// Receives the specified queue name.
    /// </summary>
    /// <remarks>
    /// Sync over async as RMQ does not support a sync consumer - Brighter pauses the message pump
    /// whilst waiting anyway,  so it is unlikely to deadlock
    /// </remarks>
    /// <param name="timeOut">The timeout in milliseconds. We retry on timeout 5 ms intervals, with a min of 5ms
    /// until the timeout value is reached. </param>
    /// <returns>Message.</returns>
    public Message[] Receive(TimeSpan? timeOut = null) => BrighterAsyncContext.Run(() => ReceiveAsync(timeOut));

    /// <summary>
    /// Receives the specified queue name.
    /// </summary>
    /// <param name="timeOut">The timeout in milliseconds. We retry on timeout 5 ms intervals, with a min of 5ms
    /// until the timeout value is reached. </param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> for the receive operation</param>
    /// <returns>Message.</returns>
    public async Task<Message[]> ReceiveAsync(TimeSpan? timeOut = null, CancellationToken cancellationToken = default(CancellationToken))
    {
        ThrowIfDisposed();
        timeOut ??= TimeSpan.FromMilliseconds(5);

        try
        {
            await EnsureChannelAsync(cancellationToken);
            
            var consumer = _consumer ?? throw new ChannelFailureException($"RmqMessageConsumer: consumer for {_queueName.Value} is null");
            if (Connection.Exchange is null) throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
           if (Connection.AmpqUri is null) throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

            if (_consumer is null)
                throw new ChannelFailureException($"RmwMessageConsumer: consumer for {_queueName.Value} is null");
            if (Connection.Exchange is null)
                throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
            if (Connection.AmpqUri is null)
                throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

            Log.RetrievingNextMessage(_logger, _queueName.Value,
                string.Join(";", _routingKeys.Select(rk => rk.Value)),
                Connection.Exchange.Name,
                Connection.AmpqUri.GetSanitizedUri());
        
            var (resultCount, results) = await consumer.DeQueue(timeOut.Value, _batchSize);

            if (results is not null && results.Length == 0)
                return [_noopMessage];

            var messages = new Message[resultCount];
            for (var i = 0; i < resultCount; i++)
            {
                var message = _messageCreator.CreateMessage(results![i]);
                _deliveryChannels.Add(message, consumer.Channel);
                messages[i] = message;

                Log.ReceivedMessage(_logger, _queueName.Value,
                    string.Join(";", _routingKeys.Select(rk => rk.Value)),
                    Connection.Exchange.Name,
                    Connection.AmpqUri.GetSanitizedUri(),
                    JsonSerializer.Serialize(message, JsonSerialisationOptions.Options));
            }

            return messages;

        }
        catch (Exception exception) when (exception is BrokerUnreachableException ||
                                          exception is AlreadyClosedException ||
                                          exception is TimeoutException)
        {
            await HandleExceptionAsync(exception, true, cancellationToken);
        }
        catch (Exception exception) when (exception is EndOfStreamException ||
                                          exception is OperationInterruptedException ||
                                          exception is NotSupportedException ||
                                          exception is BrokenCircuitException)
        {
            await HandleExceptionAsync(exception, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
        {
            await HandleExceptionAsync(exception, cancellationToken: cancellationToken);
        }

        return [_noopMessage]; // Default return in case of exception
    }

    /// <summary>
    /// Nacks the specified message, releasing it back to RabbitMQ for redelivery.
    /// Sync over Async
    /// </summary>
    /// <param name="message">The message.</param>
    public void Nack(Message message) => BrighterAsyncContext.Run(async () => await NackAsync(message));

    /// <summary>
    /// Nacks the specified message, releasing it back to RabbitMQ for redelivery.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">Cancel the nack operation</param>
    public async Task NackAsync(Message message, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var deliveryTag = message.DeliveryTag;
        try
        {
            var channel = DeliveryChannel(message);

            Log.NackingMessage(_logger, message.Id.Value, deliveryTag);
            await channel.BasicNackAsync(deliveryTag, false, true, cancellationToken);
        }
        catch (Exception exception)
        {
            Log.ErrorNackingMessage(_logger, exception, message.Id.Value, deliveryTag);
            throw;
        }
    }

    /// <summary>
    /// Rejects the specified message.
    /// </summary>
    /// <remarks>
    /// Unacceptable messages use the configured invalid-message routing key; other rejections use the native dead-letter route.
    /// The original is acknowledged only after a confirmed forward. A failed forward leaves it unacknowledged;
    /// if acknowledgement fails after forwarding, redelivery can produce a duplicate.
    /// </remarks>
    /// <param name="message">The message.</param>
    /// <param name="reason">The <see cref="MessageRejectionReason"/> that explains why we rejected the message</param>
    public bool Reject(Message message, MessageRejectionReason? reason = null) => BrighterAsyncContext.Run(async () => await RejectAsync(message, reason));

    /// <summary>
    /// Rejects the specified message.
    /// </summary>
    /// <remarks>
    /// Unacceptable messages use the configured invalid-message routing key; other rejections use the native dead-letter route.
    /// The original is acknowledged only after a confirmed forward. A failed forward leaves it unacknowledged;
    /// if acknowledgement fails after forwarding, redelivery can produce a duplicate.
    /// </remarks>
    /// <param name="message">The message.</param>
    /// <param name="reason">The <see cref="MessageRejectionReason"/> that explains why we rejected the message</param>
    /// <param name="cancellationToken">Allows the asynchronous operation to be canceled</param>
    public async Task<bool> RejectAsync(Message message, MessageRejectionReason? reason = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        try
        {
            var channel = DeliveryChannel(message);
            
            var reasonString = reason is null ? nameof(RejectionReason.DeliveryError) : reason.RejectionReason.ToString();
            var description = reason is null ? "unknown" : reason.Description ?? "unknown";

            Log.NoAckMessage(_logger, message.Id.Value, message.DeliveryTag, reasonString, description);

            if (reason?.RejectionReason == RejectionReason.Unacceptable && !RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
            {
                await ForwardToInvalidChannelAsync(channel, message, reason, cancellationToken);
                await AcknowledgeAsync(message, cancellationToken);
                return true;
            }

            //if we have a DLQ, this will force over to the DLQ
            await channel.BasicRejectAsync(message.DeliveryTag, false, cancellationToken);
            return true;
        }
        catch (Exception exception)
        {
            Log.ErrorNoAckMessage(_logger, exception, message.Id.Value);
            throw;
        }
    }

    /// <summary>
    /// Requeues the specified message.
    /// </summary>
    /// <param name="message">The message to requeue.</param>
    /// <param name="timeout">Time to delay delivery of the message.</param>
    /// <returns>True once the retry is accepted and the original delivery is acknowledged.</returns>
    /// <remarks>
    /// <para>
    /// This operation is not atomic. The message is first published back to the queue, and only then
    /// is the original message acknowledged (removed from the queue). This ordering is intentional to
    /// minimize message loss risk:
    /// </para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>If the publish fails, the original message remains on the queue (at-least-once delivery).</description>
    ///   </item>
    ///   <item>
    ///     <description>If the ack fails after a successful publish, the message may be delivered twice
    ///     (duplicate risk, not loss). Consumers should be idempotent to handle this scenario.</description>
    ///   </item>
    /// </list>
    /// </remarks>
    public bool Requeue(Message message, TimeSpan? timeout = null) => BrighterAsyncContext.Run(() => RequeueCoreAsync(message, timeout, true, default));

    /// <summary>
    /// Requeues the specified message asynchronously.
    /// </summary>
    /// <param name="message">The message to requeue.</param>
    /// <param name="timeout">Time to delay delivery of the message.</param>
    /// <param name="cancellationToken">Allows the asynchronous operation to be canceled.</param>
    /// <returns>True once the retry is accepted and the original delivery is acknowledged.</returns>
    /// <remarks>
    /// <para>
    /// This operation is not atomic. The message is first published back to the queue, and only then
    /// is the original message acknowledged (removed from the queue). This ordering is intentional to
    /// minimize message loss risk:
    /// </para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>If the publish fails, the original message remains on the queue (at-least-once delivery).</description>
    ///   </item>
    ///   <item>
    ///     <description>If the ack fails after a successful publish, the message may be delivered twice
    ///     (duplicate risk, not loss). Consumers should be idempotent to handle this scenario.</description>
    ///   </item>
    /// </list>
    /// </remarks>
    public Task<bool> RequeueAsync(Message message, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) => RequeueCoreAsync(message, timeout, false, cancellationToken);

    private async Task<bool> RequeueCoreAsync(Message message, TimeSpan? timeout, bool synchronous, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            timeout ??= TimeSpan.Zero;
            if (timeout < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout));
            if (RetryMode == RequeueSchedulerMode.Native)
                RmqRetry.Seconds(timeout.Value);

            Log.RequeueingMessage(_logger, message.Id.Value, timeout.Value.TotalMilliseconds);

            var deliveryChannel = DeliveryChannel(message);

            var scheduler = RetryMode == RequeueSchedulerMode.Native ? NativeScheduler() : _scheduler;
            try
            {
                if (synchronous && scheduler is IAmAMessageRequeueSchedulerSync sync)
                    sync.Requeue(message, _queueName, timeout.Value);
                else if (!synchronous && scheduler is IAmAMessageRequeueSchedulerAsync asyncScheduler)
                    await asyncScheduler.RequeueAsync(message, _queueName, timeout.Value, cancellationToken);
                else
                    throw new ConfigurationException("The selected scheduler must support queue-targeted retries for this consumer API.");
            }
            catch (Exception ex) when (deliveryChannel.IsOpen && !cancellationToken.IsCancellationRequested
                && ex is not ConfigurationException and not ArgumentOutOfRangeException)
            {
                throw new ChannelFailureException("RabbitMQ retry scheduling failed while the original delivery was still open.", ex)
                {
                    RetryOnSameDelivery = true
                };
            }

            var deliveryTag = message.DeliveryTag;
            Log.DeletingMessage(_logger, message.Id.Value, deliveryTag);
            await deliveryChannel.BasicAckAsync(deliveryTag, false, cancellationToken);

            return true;
        }
        catch (Exception exception) when (exception is ConfigurationException or ArgumentOutOfRangeException)
        {
            exception.Data[ChannelFailureException.StopPumpOnRequeueFailureKey] = true;
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not ChannelFailureException)
        {
            Log.ErrorRequeueingMessage(_logger, exception, message.Id.Value);
            throw new ChannelFailureException("RabbitMQ could not complete the retry and acknowledge the original delivery.", exception);
        }
    }
 
    private IChannel DeliveryChannel(Message message)
    {
        // Delivery tags are scoped to the channel that RabbitMQ used to deliver the message.
        if (_deliveryChannels.TryGetValue(message, out var channel) && channel.IsOpen)
            return channel;
        throw new ChannelFailureException("The original RabbitMQ delivery channel is unavailable.");
    }

    protected virtual async Task EnsureChannelAsync(CancellationToken cancellationToken = default)
    {
        if (Channel == null || Channel.IsClosed)
        {
            await EnsureBrokerAsync(_queueName, _makeChannels, cancellationToken: cancellationToken);

            if (_makeChannels == OnMissingChannel.Create)
            {
                await CreateQueueAsync(cancellationToken);
                await BindQueueAsync(cancellationToken);
            }
            else if (_makeChannels == OnMissingChannel.Validate)
            {
                await ValidateQueueAsync(cancellationToken);
            }
            else if (_makeChannels == OnMissingChannel.Assume)
            {
                //-- pass, here for clarity on fall through to use of queue directly on assume
            }

            if (RetryMode == RequeueSchedulerMode.Native)
                await RmqDelayedRequeue.EnsureTopologyAsync(Channel!, Connection.RequeueTopologyPrefix, _queueName, _makeChannels, cancellationToken);

            await CreateConsumerAsync(cancellationToken);

            if (Channel is null)
                throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");
            if (Connection.Exchange is null)
                throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
            if (Connection.AmpqUri is null)
                throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

            Log.CreatedChannel(_logger, Channel.ChannelNumber, _queueName.Value,
                string.Join(";", _routingKeys.Select(rk => rk.Value)),
                Connection.Exchange.Name,
                Connection.AmpqUri.GetSanitizedUri());
        }
    }

    /// <summary>
    /// Declares and binds (or validates) the queue this consumer reads from, honouring
    /// <see cref="Subscription.MakeChannels"/>, so that a channel factory can do so before handing out a channel.
    /// With <see cref="OnMissingChannel.Assume"/> this does no broker I/O.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    internal Task EnsureChannelExistsAsync(CancellationToken cancellationToken = default)
        => _makeChannels == OnMissingChannel.Assume ? Task.CompletedTask : EnsureChannelAsync(cancellationToken);

    private async Task CancelConsumerAsync(CancellationToken cancellationToken)
    {
        var consumer = _consumer;
        _consumer = null;
        if (consumer != null && Channel != null)
        {
            if (consumer.IsRunning)
            {
                await Channel.BasicCancelAsync(_consumerTag, cancellationToken: cancellationToken);
            }
        }
    }

    private async Task CreateConsumerAsync(CancellationToken cancellationToken)
    {
        if (Channel is null)
            throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
        if (Connection.AmpqUri is null)
            throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

        _consumer = new PullConsumer(Channel, LoggerFactory);
        if (_consumer is null)
            throw new InvalidOperationException($"RmqMessageConsumer: consumer for {_queueName.Value} is null");

        await _consumer.SetChannelBatchSizeAsync(_batchSize);

        await Channel.BasicConsumeAsync(_queueName.Value,
            false,
            _consumerTag,
            true,
            false,
            SetQueueArguments(),
            _consumer,
            cancellationToken: cancellationToken);

        Log.CreatedConsumer(_logger, _queueName.Value,
            string.Join(";", _routingKeys.Select(rk => rk.Value)),
            Connection.Exchange.Name,
            Connection.AmpqUri.GetSanitizedUri());
    }

    private async Task ForwardToInvalidChannelAsync(IChannel channel, Message message, MessageRejectionReason reason, CancellationToken cancellationToken)
    {
        var originalTopic = message.Header.Topic;
        try
        {
            message.Header.Bag[HeaderNames.ORIGINAL_TOPIC] = originalTopic.Value;
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            message.Header.Bag[HeaderNames.ORIGINAL_TYPE] = message.Header.MessageType.ToString();
#pragma warning restore CS0618
            message.Header.Bag[HeaderNames.REJECTION_REASON] = reason.RejectionReason.ToString();
            message.Header.Bag[HeaderNames.REJECTION_MESSAGE] = reason.Description ?? string.Empty;
            message.Header.Bag[HeaderNames.REJECTION_TIMESTAMP] = DateTimeOffset.UtcNow.ToString("o");
            message.Header.Topic = InvalidMessageRoutingKey!;
            var publisher = new RmqMessagePublisher(channel, Connection);
            await publisher.PublishMessageAsync(message, cancellationToken: cancellationToken, mandatory: true);
        }
        finally
        {
            message.Header.Topic = originalTopic;
        }
    }

    private async Task CreateQueueAsync(CancellationToken cancellationToken)
    {
        if (Channel is null)
            throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
        if (Connection.AmpqUri is null)
            throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

        Log.CreatingQueue(_logger, _queueName.Value, Connection.AmpqUri.GetSanitizedUri());
        await Channel.QueueDeclareAsync(_queueName.Value, _isDurable, false, false, SetQueueArguments(),
            cancellationToken: cancellationToken);

        if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
        {
            await Channel.QueueDeclareAsync(InvalidMessageRoutingKey.Value, _isDurable, false, false,
                cancellationToken: cancellationToken);
        }

        if (_hasDlq)
        {
            await Channel.QueueDeclareAsync(_deadLetterQueueName!.Value, _isDurable, false, false,
                cancellationToken: cancellationToken);
        }
    }

    private async Task BindQueueAsync(CancellationToken cancellationToken)
    {
        if (Channel is null)
            throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
        if (Connection.AmpqUri is null)
            throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

        foreach (var key in _routingKeys)
        {
            await Channel.QueueBindAsync(_queueName.Value, Connection.Exchange.Name, key.Value,
                cancellationToken: cancellationToken);
        }

        if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
        {
            await Channel.QueueBindAsync(InvalidMessageRoutingKey.Value, Connection.Exchange.Name,
                InvalidMessageRoutingKey.Value, cancellationToken: cancellationToken);
        }

        if (_hasDlq)
        {
            await Channel.QueueBindAsync(_deadLetterQueueName!.Value, GetDeadletterExchangeName(),
                _deadLetterRoutingKey!.Value, cancellationToken: cancellationToken);
        }
    }

    private async Task HandleExceptionAsync(Exception exception, bool resetConnection = false, CancellationToken cancellationToken = default)
    {
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null", exception);
        if (Connection.AmpqUri is null)
            throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null", exception);

        Log.ErrorListeningToQueue(_logger, exception, _queueName.Value,
            string.Join(";", _routingKeys.Select(rk => rk.Value)),
            Connection.Exchange.Name,
            Connection.AmpqUri.GetSanitizedUri());

        if (resetConnection)
            await ResetConnectionToBrokerAsync(cancellationToken);
        throw new ChannelFailureException("Error connecting to RabbitMQ, see inner exception for details", exception);
    }

    private async Task ValidateQueueAsync(CancellationToken cancellationToken)
    {
        if (Channel is null)
            throw new ChannelFailureException($"RmqMessageConsumer: channel {_queueName.Value} is null");
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");
        if (Connection.AmpqUri is null)
            throw new ConfigurationException($"RmqMessageConsumer: ampqUri for {_queueName.Value} is null");

        Log.ValidatingQueue(_logger, _queueName.Value, Connection.AmpqUri.GetSanitizedUri());

        try
        {
            await Channel.QueueDeclarePassiveAsync(_queueName.Value, cancellationToken);
            if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
                await Channel.QueueDeclarePassiveAsync(InvalidMessageRoutingKey.Value, cancellationToken);
        }
        catch (Exception e)
        {
            throw new BrokerUnreachableException(e);
        }
    }

    private Dictionary<string, object?> SetQueueArguments()
    {
        var arguments = new Dictionary<string, object?>();

        // Set queue type for quorum queues
        if (_queueType == QueueType.Quorum)
        {
            arguments.Add("x-queue-type", "quorum");
        }

        if (_highAvailability)
        {
            // Only work for RabbitMQ Server version before 3.0
            //http://www.rabbitmq.com/blog/2012/11/19/breaking-things-with-rabbitmq-3-0/
            arguments.Add("x-ha-policy", "all");
        }

        if (_hasDlq)
        {
            //You can set a different exchange for the DLQ to the Queue
            arguments.Add("x-dead-letter-exchange", GetDeadletterExchangeName());
            arguments.Add("x-dead-letter-routing-key", _deadLetterRoutingKey?.Value);
        }

        if (_ttl.HasValue)
        {
            arguments.Add("x-message-ttl", Convert.ToInt32(_ttl.Value.TotalMilliseconds));
        }

        if (_maxQueueLength.HasValue)
        {
            arguments.Add("x-max-length", _maxQueueLength.Value);
            arguments.Add("x-overflow", _hasDlq && _queueType != QueueType.Quorum ? "reject-publish-dlx" : "reject-publish");
        }

        return arguments;
    }

    private RmqMessageProducer NativeScheduler()
    {
#pragma warning disable CS0420 // LazyInitializer handles the memory barrier for the volatile field
        return LazyInitializer.EnsureInitialized(ref _requeueProducer, ref _requeueProducerInitialized,
            ref _requeueProducerLock, () => new RmqMessageProducer(Connection, new RmqPublication { MakeChannels = OnMissingChannel.Assume }, LoggerFactory))!;
#pragma warning restore CS0420
    }

    private string GetDeadletterExchangeName()
    {
        //never likely to happen as caller will generally have asserted this
        if (Connection.Exchange is null)
            throw new ConfigurationException($"RmqMessageConsumer: exchange for {_queueName.Value} is null");

        return Connection.DeadLetterExchange is not null ? Connection.DeadLetterExchange.Name : Connection.Exchange.Name;
    }


    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try
        {
            BrighterAsyncContext.Run(() => CancelConsumerAsync(CancellationToken.None));
        }
        finally
        {
            try
            {
                _requeueProducer?.Dispose();
            }
            finally
            {
                base.Dispose();
            }
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try
        {
            await CancelConsumerAsync(CancellationToken.None);
        }
        finally
        {
            try
            {
                if (_requeueProducer != null) await _requeueProducer.DisposeAsync();
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(RmqMessageConsumer));
    }

    ~RmqMessageConsumer()
    {
        Dispose(false);
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Acknowledging message {Id} as completed with delivery tag {DeliveryTag}")]
        public static partial void AcknowledgingMessage(ILogger logger, string id, ulong deliveryTag);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: Error acknowledging message {Id} as completed with delivery tag {DeliveryTag}")]
        public static partial void ErrorAcknowledgingMessage(ILogger logger, Exception exception, string id, ulong deliveryTag);

        [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Purging channel {ChannelName}")]
        public static partial void PurgingChannel(ILogger logger, string channelName);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: Error purging channel {ChannelName}")]
        public static partial void ErrorPurgingChannel(ILogger logger, Exception exception, string channelName);

        [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Preparing to retrieve next message from queue {ChannelName} with routing key {RoutingKeys} via exchange {ExchangeName} on subscription {URL}")]
        public static partial void RetrievingNextMessage(ILogger logger, string channelName, string routingKeys, string exchangeName, string url);

        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Received message from queue {ChannelName} with routing key {RoutingKeys} via exchange {ExchangeName} on subscription {URL}, message: {Request}")]
        public static partial void ReceivedMessage(ILogger logger, string channelName, string routingKeys, string exchangeName, string url, string request);

        [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Re-queueing message {Id} with a delay of {Delay} milliseconds")]
        public static partial void RequeueingMessage(ILogger logger, string id, double delay);

        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Deleting message {Id} with delivery tag {DeliveryTag} as re-queued")]
        public static partial void DeletingMessage(ILogger logger, string id, ulong deliveryTag);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: Error re-queueing message {Id}")]
        public static partial void ErrorRequeueingMessage(ILogger logger, Exception exception, string id);

        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Nacking message {Id} with delivery tag {DeliveryTag} for redelivery")]
        public static partial void NackingMessage(ILogger logger, string id, ulong deliveryTag);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: Error nacking message {Id} with delivery tag {DeliveryTag}")]
        public static partial void ErrorNackingMessage(ILogger logger, Exception exception, string id, ulong deliveryTag);

        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: NoAck message {Id} with delivery tag {DeliveryTag} because {Reason} due to {Description}")]
        public static partial void NoAckMessage(ILogger logger, string id, ulong deliveryTag, string reason, string description);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: Error try to NoAck message {Id}")]
        public static partial void ErrorNoAckMessage(ILogger logger, Exception exception, string id);

        [LoggerMessage(LogLevel.Information,
            "RmqMessageConsumer: Created rabbitmq channel {ConsumerNumber} for queue {ChannelName} with routing key/s {RoutingKeys} via exchange {ExchangeName} on subscription {URL}")]
        public static partial void CreatedChannel(ILogger logger, int consumerNumber, string channelName, string routingKeys, string exchangeName, string url);

        [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Created consumer for queue {ChannelName} with routing key {Topic} via exchange {ExchangeName} on subscription {URL}")]
        public static partial void CreatedConsumer(ILogger logger, string channelName, string topic, string exchangeName, string url);

        [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Creating queue {ChannelName} on subscription {URL}")]
        public static partial void CreatingQueue(ILogger logger, string channelName, string url);

        [LoggerMessage(LogLevel.Error, "RmqMessageConsumer: There was an error listening to queue {ChannelName} via exchange {RoutingKeys} via exchange {ExchangeName} on subscription {URL}")]
        public static partial void ErrorListeningToQueue(ILogger logger, Exception exception, string channelName, string routingKeys, string exchangeName, string url);

        [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Validating queue {ChannelName} on subscription {URL}")]
        public static partial void ValidatingQueue(ILogger logger, string channelName, string url);
    }
}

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
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;
using Polly.CircuitBreaker;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using RabbitMQ.Client;

namespace Paramore.Brighter.MessagingGateway.RMQ.Sync
{
    /// <summary>
    /// Class RmqMessageConsumer.
    /// The <see cref="RmqMessageConsumer"/> is used on the server to receive messages from the broker. It abstracts away the details of 
    /// inter-process communication tasks from the server. It handles subscription establishment, request reception and dispatching, 
    /// result sending, and error handling.
    /// <remarks>This version of the consumer supports the RMQ V6 Client and its blocking API. For support of the V7 non-blocking API, please use
    /// the package Paramore.Brighter.MessagingGateway.RMQ.Async.
    /// </remarks>
    /// </summary>
    public partial class RmqMessageConsumer : RmqMessageGateway, IAmAMessageConsumerSync, IHaveAMessagingSystem
    {
        /// <inheritdoc />
        public MessagingSystem MessagingSystem => MessagingSystem.RabbitMQ;

        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<RmqMessageConsumer>();

        private readonly ConditionalWeakTable<Message, IModel> _deliveryChannels = new();
        private PullConsumer? _consumer;
        private int _disposed;
        private RmqMessageProducer? _requeueProducer;
        private volatile bool _requeueProducerInitialized;
        private object? _requeueProducerLock;
        internal WireMessageMapping? WireMapping { get; set; }
        internal Func<RmqWireMessage, RmqWireMessage>? MapFromWire { get; set; }
        internal Func<Message, RmqWireMessage, RmqWireMessage>? MapToWire { get; set; }

        private readonly IAmAMessageScheduler? _scheduler;
        private readonly ChannelName _queueName;
        private readonly RoutingKeys _routingKeys;
        private readonly bool _isDurable;
        private readonly Message _noopMessage = new Message();
        private readonly string _consumerTag;
        private readonly OnMissingChannel _makeChannels;
        private readonly ushort _batchSize;
        private readonly bool _highAvailability;
        private readonly ChannelName? _deadLetterQueueName;
        private readonly RoutingKey? _deadLetterRoutingKey;
        private readonly bool _hasDlq;
        private readonly TimeSpan? _ttl;
        private readonly int? _maxQueueLength;

        /// <summary>The destination queue type when Brighter declares the queue.</summary>
        public QueueType QueueType { get; init; }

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
        /// <param name="scheduler">Optional scheduler for delayed message delivery when native delay is not supported</param>
        public RmqMessageConsumer(
            RmqMessagingGatewayConnection connection,
            ChannelName queueName,
            RoutingKey routingKey,
            bool isDurable,
            bool highAvailability = false,
            int batchSize = 1,
            ChannelName? deadLetterQueueName = null,
            RoutingKey? deadLetterRoutingKey = null,
            TimeSpan? ttl = null,
            int? maxQueueLength = null,
            OnMissingChannel makeChannels = OnMissingChannel.Create,
            IAmAMessageScheduler? scheduler = null)
            : this(connection, queueName, new RoutingKeys([routingKey]), isDurable, highAvailability,
                batchSize, deadLetterQueueName, deadLetterRoutingKey, ttl, maxQueueLength, makeChannels, scheduler)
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
        /// <param name="scheduler">Optional scheduler for delayed message delivery when native delay is not supported</param>
        public RmqMessageConsumer(
            RmqMessagingGatewayConnection connection,
            ChannelName queueName,
            RoutingKeys routingKeys,
            bool isDurable,
            bool highAvailability = false,
            int batchSize = 1,
            ChannelName? deadLetterQueueName = null,
            RoutingKey? deadLetterRoutingKey = null,
            TimeSpan? ttl = null,
            int? maxQueueLength = null,
            OnMissingChannel makeChannels = OnMissingChannel.Create,
            IAmAMessageScheduler? scheduler = null)
            : base(connection)
        {
            _queueName = queueName;
            _routingKeys = routingKeys;
            _isDurable = isDurable;
            _highAvailability = highAvailability;
            _batchSize = Convert.ToUInt16(batchSize);
            _makeChannels = makeChannels;
            _consumerTag = Connection.Name + Uuid.New();
            _deadLetterQueueName = deadLetterQueueName;
            _deadLetterRoutingKey = deadLetterRoutingKey;
            //NOTE: Weird because netstandard20 can't understand that isnullor empty checks for null
            _hasDlq = !string.IsNullOrEmpty(deadLetterQueueName ?? string.Empty) && !string.IsNullOrEmpty(_deadLetterRoutingKey ?? string.Empty);
            _ttl = ttl;
            _maxQueueLength = maxQueueLength;
            _scheduler = scheduler;
            RetryMode = connection.RequeueScheduler;
        }

        /// <summary>
        /// Acknowledges the specified message.
        /// </summary>
        /// <param name="message">The message.</param>
        public void Acknowledge(Message message)
        {
            ThrowIfDisposed();
            var deliveryTag = message.DeliveryTag;
            try
            {
                var channel = DeliveryChannel(message);
                Log.AcknowledgingMessage(s_logger, message.Id.Value, deliveryTag);
                channel.BasicAck(deliveryTag, false);
            }
            catch (Exception exception)
            {
                Log.ErrorAcknowledgingMessage(s_logger, exception, message.Id.Value, deliveryTag);
                throw;
            }
        }

        /// <summary>
        /// Purges the broker queue and locally prefetched messages, preserving deliveries already returned to the caller.
        /// </summary>
        public void Purge()
        {
            ThrowIfDisposed();
            try
            {
                EnsureChannel();
                Log.PurgingChannel(s_logger, _queueName.Value);
                _consumer?.stopForPurge(_consumerTag);

                try
                {
                    Channel!.QueuePurge(_queueName.Value);
                }
                catch (OperationInterruptedException operationInterruptedException)
                {
                    if (operationInterruptedException.ShutdownReason.ReplyCode == 404) { return; }

                    throw;
                }
                finally
                {
                    if (Channel is { IsOpen: true })
                    {
                        CreateConsumer();
                    }
                }
            }
            catch (Exception exception)
            {
                Log.ErrorPurgingChannel(s_logger, exception, _queueName.Value);
                throw;
            }
        }
        
        /// <summary>
        /// Nacks the specified message, releasing it back to RabbitMQ for redelivery.
        /// </summary>
        /// <param name="message">The message.</param>
        public void Nack(Message message)
        {
            ThrowIfDisposed();
            var deliveryTag = message.DeliveryTag;
            try
            {
                var channel = DeliveryChannel(message);
                Log.NackingMessage(s_logger, message.Id.Value, deliveryTag);
                channel.BasicNack(deliveryTag, false, true);
            }
            catch (Exception exception)
            {
                Log.ErrorNackingMessage(s_logger, exception, message.Id.Value, deliveryTag);
                throw;
            }
        }

        /// <summary>
        /// Receives the specified queue name.
        /// </summary>
        /// <param name="timeOut">The timeout in milliseconds. We retry on timeout 5 ms intervals, with a min of 5ms
        /// until the timeout value is reached. </param>
        /// <returns>Message.</returns>
        public Message[] Receive(TimeSpan? timeOut = null)
        {
            ThrowIfDisposed();
           
            if (Connection.Exchange is null)
                throw new InvalidOperationException("RmqMessageConsumer.Receive - value of Connection.Exchange cannot be null");
            
            if (Connection.AmpqUri is null)
                throw new InvalidOperationException("RmqMessageConsumer.Receive - value of Connection.AmpqUri cannot be null");

            Log.PreparingToRetrieveMessage(s_logger, _queueName.Value, string.Join(";", _routingKeys.Select(rk => rk.Value)), Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri());
            
            timeOut ??= TimeSpan.FromMilliseconds(5);

            try
            {
                EnsureChannel();

                //NOTE: EnsureChannel means that _consumer cannot be null
                var consumer = _consumer!;
                var (resultCount, results) = consumer.DeQueue(timeOut.Value, _batchSize);

                if (results != null && results.Length != 0)
                {
                    var messages = new Message[resultCount];
                    for (var i = 0; i < resultCount; i++)
                    {
                        var message = RmqMessageCreator.CreateMessage(results[i], consumer.Model, MapFromWire, WireMapping);
                        _deliveryChannels.Add(message, consumer.Model);
                        messages[i] = message;

                        Log.ReceivedMessage(s_logger, _queueName.Value, string.Join(";", _routingKeys.Select(rk => rk.Value)), Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri(), JsonSerializer.Serialize(message, JsonSerialisationOptions.Options));
                    }

                    return messages;
                }
                else
                {
                    
                    return [_noopMessage];
                }
            }
            catch (Exception exception) when (exception is BrokerUnreachableException ||
                                              exception is AlreadyClosedException ||
                                              exception is TimeoutException)
            {
                HandleException(exception, true);
            }
            catch (Exception exception) when (exception is EndOfStreamException ||
                                              exception is OperationInterruptedException ||
                                              exception is NotSupportedException ||
                                              exception is BrokenCircuitException)
            {
                HandleException(exception);
            }
            catch (Exception exception)
            {
                HandleException(exception);
            }

            return [_noopMessage]; // Default return in case of exception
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
        public bool Reject(Message message, MessageRejectionReason? reason = null)
        {
            ThrowIfDisposed();
            try
            {
                var channel = DeliveryChannel(message);
                var reasonString = reason is null ? nameof(RejectionReason.DeliveryError) : reason.RejectionReason.ToString();
                var description = reason is null ? "unknown" : reason.Description ?? "unknown";
            
                Log.NoAckMessage(s_logger, message.Id.Value, message.DeliveryTag, reasonString, description);
                
                if (reason?.RejectionReason == RejectionReason.Unacceptable && !RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
                {
                    ForwardToInvalidChannel(channel, message, reason);
                    Acknowledge(message);
                    return true;
                }

                //if we have a DLQ, this will force over to the DLQ
                channel.BasicReject(message.DeliveryTag, false);
                return true;
            }
            catch (Exception exception)
            {
                Log.ErrorNoAckMessage(s_logger, exception, message.Id.Value);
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
        public bool Requeue(Message message, TimeSpan? timeout = null)
        {
            ThrowIfDisposed();
            try
            {
                timeout ??= TimeSpan.Zero;
                if (timeout < TimeSpan.Zero)
                    throw new ArgumentOutOfRangeException(nameof(timeout));
                if (RetryMode == RequeueSchedulerMode.Native)
                    RmqRetry.Seconds(timeout.Value);

                Log.RequeueingMessage(s_logger, message.Id.Value, timeout.Value.TotalMilliseconds);
                var deliveryChannel = DeliveryChannel(message);

                var scheduler = RetryMode == RequeueSchedulerMode.Native ? NativeScheduler() : _scheduler;
                if (scheduler is not IAmAMessageRequeueSchedulerSync retryScheduler)
                    throw new ConfigurationException("The selected scheduler must support synchronous queue-targeted retries.");
                try
                {
                    retryScheduler.Requeue(message, _queueName, timeout.Value);
                }
                catch (Exception ex) when (deliveryChannel.IsOpen && ex is not ConfigurationException and not ArgumentOutOfRangeException)
                {
                    throw new ChannelFailureException("RabbitMQ retry scheduling failed while the original delivery was still open.", ex)
                    {
                        RetryOnSameDelivery = true
                    };
                }

                var deliveryTag = message.DeliveryTag;
                Log.DeletingMessage(s_logger, message.Id.Value, deliveryTag);
                deliveryChannel.BasicAck(deliveryTag, false);

                return true;
            }
            catch (Exception exception) when (exception is ConfigurationException or ArgumentOutOfRangeException)
            {
                exception.Data[ChannelFailureException.StopPumpOnRequeueFailureKey] = true;
                throw;
            }
            catch (Exception exception) when (exception is not ChannelFailureException)
            {
                Log.ErrorRequeueingMessage(s_logger, exception, message.Id.Value);
                throw new ChannelFailureException("RabbitMQ could not complete the retry and acknowledge the original delivery.", exception);
            }
        }

        private RmqMessageProducer NativeScheduler()
        {
#pragma warning disable CS0420 // LazyInitializer handles the memory barrier for the volatile field
            return LazyInitializer.EnsureInitialized(ref _requeueProducer, ref _requeueProducerInitialized,
                ref _requeueProducerLock, () => new RmqMessageProducer(Connection, new RmqPublication { MakeChannels = OnMissingChannel.Assume, MapToWire = MapToWire, WireMapping = WireMapping }))!;
#pragma warning restore CS0420
        }


        private IModel DeliveryChannel(Message message)
        {
            // Delivery tags are scoped to the channel that RabbitMQ used to deliver the message.
            if (_deliveryChannels.TryGetValue(message, out var channel) && channel.IsOpen)
                return channel;
            throw new ChannelFailureException("The original RabbitMQ delivery channel is unavailable.");
        }

        protected virtual void EnsureChannel()
        {
            if (Connection.Exchange is null)
                throw new InvalidOperationException("RmqMessageConsumer.EnsureChannel - value of Connection.Exchange cannot be null");
            
            if (Connection.AmpqUri is null)
                throw new InvalidOperationException("RmqMessageConsumer.EnsureChannel - value of Connection.AmpqUri cannot be null");
            
            if (Channel == null || Channel.IsClosed)
            {
                EnsureBroker(_queueName, _makeChannels);

                if (_makeChannels == OnMissingChannel.Create)
                {
                    CreateQueue();
                    BindQueue();
                }
                else if (_makeChannels == OnMissingChannel.Validate)
                {
                    ValidateQueue();
                }
                else if (_makeChannels == OnMissingChannel.Assume)
                {
                    ; //-- pass, here for clarity on fall through to use of queue directly on assume
                }

                if (RetryMode == RequeueSchedulerMode.Native)
                    RmqDelayedRequeue.EnsureTopology(Channel!, Connection.RequeueTopologyPrefix, _queueName, _makeChannels);

                CreateConsumer();

                Log.CreatedChannel(s_logger, Channel!.ChannelNumber, _queueName.Value, string.Join(";", _routingKeys.Select(rk => rk.Value)), Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri());
            }
        }

        /// <summary>
        /// Declares and binds (or validates) the queue this consumer reads from, honouring
        /// <see cref="Subscription.MakeChannels"/>, so that a channel factory can do so before handing out a channel.
        /// With <see cref="OnMissingChannel.Assume"/> this does no broker I/O.
        /// </summary>
        internal void EnsureChannelExists()
        {
            if (_makeChannels == OnMissingChannel.Assume) return;
            EnsureChannel();
        }

        private void CancelConsumer()
        {
            var consumer = _consumer;
            _consumer = null;
            if (consumer != null)
            {
                if (consumer.IsRunning && Channel != null)
                {
                    consumer.stopForDispose(_consumerTag);
                }
            }
        }

        private void CreateConsumer()
        {
            if (Channel == null)
                throw new InvalidOperationException("RmqMessageConsumer.CreateConsumer - value of Channel cannot be null");
            
            if (Connection.Exchange is null)
                throw new InvalidOperationException("RmqMessageConsumer.CreateConsumer - value of Connection.Exchange cannot be null");
            
            if (Connection.AmpqUri is null)
                throw new InvalidOperationException("RmqMessageConsumer.CreateConsumer - value of Connection.AmpqUri cannot be null");
            
            _consumer = new PullConsumer(Channel, _batchSize);

            Channel.BasicConsume(_queueName.Value, false, _consumerTag, false, false, SetQueueArguments(), _consumer);

            Log.CreatedConsumer(s_logger, _queueName.Value, string.Join(";", _routingKeys.Select(rk => rk.Value)), Connection.Exchange.Name, Connection.AmpqUri.GetSanitizedUri());
        }

        private void ForwardToInvalidChannel(IModel channel, Message message, MessageRejectionReason reason)
        {
            var originalTopic = message.Header.Topic;
            BasicReturnEventArgs? returned = null;
            EventHandler<BasicReturnEventArgs> onReturn = (_, args) => Interlocked.Exchange(ref returned, args);
            channel.BasicReturn += onReturn;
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
                channel.ConfirmSelect();
                var publisher = new RmqMessagePublisher(channel, Connection);
                publisher.PublishMessage(message, mandatory: true);
                channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(Connection.ContinuationTimeout));
                if (Volatile.Read(ref returned) != null)
                    throw new ChannelFailureException($"Unable to route message to invalid channel {InvalidMessageRoutingKey}");
            }
            finally
            {
                channel.BasicReturn -= onReturn;
                message.Header.Topic = originalTopic;
            }
        }

        private void CreateQueue()
        {
            if (Channel == null)
                throw new InvalidOperationException("RmqMessageConsumer.CreateQueue - value of Channel cannot be null");
            
            if (Connection.AmpqUri is null)
                throw new InvalidOperationException("RmqMessageConsumer.CreateQueue - value of Connection.AmpqUri cannot be null");
            
            Log.CreatingQueue(s_logger, _queueName.Value, Connection.AmpqUri.GetSanitizedUri());
            Channel.QueueDeclare(_queueName.Value, _isDurable, false, false, SetQueueArguments());
            if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
                Channel.QueueDeclare(InvalidMessageRoutingKey.Value, _isDurable, false, false, new Dictionary<string, object>());
            //NOTE: hasDlq cannot be true if _deadLetterQueuename is null
            if (_hasDlq) Channel.QueueDeclare(_deadLetterQueueName!.Value, _isDurable, false, false, new Dictionary<string, object>());
        }

        private void BindQueue()
        {
            if (Channel == null)
                throw new InvalidOperationException("RmqMessageConsumer.BindQueue - value of Channel cannot be null");
            
            if (Connection.Exchange is null)
                throw new InvalidOperationException("RmqMessageConsumer.BindQueue - value of Connection.Exchange cannot be null");
            
            foreach (var key in _routingKeys)
            {
                Channel.QueueBind(_queueName.Value, Connection.Exchange.Name, key, new Dictionary<string, object>());
            }

            if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
                Channel.QueueBind(InvalidMessageRoutingKey.Value, Connection.Exchange.Name, InvalidMessageRoutingKey.Value, new Dictionary<string, object>());

            if (_hasDlq)
                //NOTE: hasDlq cannot be true if _deadLetterQueuename -r _deadLetterRoutingKey is null
                Channel.QueueBind(_deadLetterQueueName!.Value, GetDeadletterExchangeName(), _deadLetterRoutingKey!.Value, new Dictionary<string, object>());
        }

        private void HandleException(Exception exception, bool resetConnection = false)
        {
            Log.ErrorListeningToQueue(s_logger, exception, _queueName.Value, string.Join(";", _routingKeys.Select(rk => rk.Value)), Connection.Exchange?.Name ?? string.Empty, Connection.AmpqUri?.GetSanitizedUri() ?? string.Empty);
            if (resetConnection) ResetConnectionToBroker();
            throw new ChannelFailureException("Error connecting to RabbitMQ, see inner exception for details", exception);
        }
        
        private void ValidateQueue()
        {
            if (Channel == null)
                throw new InvalidOperationException("RmqMessageConsumer.ValidateQueue - value of Channel cannot be null");
            
            Log.ValidatingQueue(s_logger, _queueName.Value, Connection.AmpqUri!.GetSanitizedUri());

            try
            {
                Channel.QueueDeclarePassive(_queueName.Value);
                if (!RoutingKey.IsNullOrEmpty(InvalidMessageRoutingKey))
                    Channel.QueueDeclarePassive(InvalidMessageRoutingKey.Value);
            }
            catch (Exception e)
            {
                throw new BrokerUnreachableException(e);
            }
        }

        private Dictionary<string, object> SetQueueArguments()
        {
            var arguments = new Dictionary<string, object>();
            if (QueueType == QueueType.Quorum)
            {
                if (!_isDurable || _highAvailability)
                    throw new ConfigurationException("Quorum queues require durability and do not support classic queue mirroring.");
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
                //NOTE: hasDlq cannot be true if _deadLetterQueuename -r _deadLetterRoutingKey is null
                arguments.Add("x-dead-letter-exchange", GetDeadletterExchangeName());
                arguments.Add("x-dead-letter-routing-key", _deadLetterRoutingKey!.Value);
            }

            if (_ttl.HasValue)
            {
                arguments.Add("x-message-ttl", Convert.ToInt32(_ttl.Value.TotalMilliseconds));
            }

            if (_maxQueueLength.HasValue)
            {
                arguments.Add("x-max-length", _maxQueueLength.Value);
                arguments.Add("x-overflow", _hasDlq && QueueType != QueueType.Quorum ? "reject-publish-dlx" : "reject-publish");
            }

            return arguments;
        }

        private string GetDeadletterExchangeName()
        {
            return Connection.DeadLetterExchange == null
                ? Connection.Exchange!.Name
                : Connection.DeadLetterExchange.Name;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public override void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            try
            {
                CancelConsumer();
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

            [LoggerMessage(LogLevel.Debug, "RmqMessageConsumer: Preparing to retrieve next message from queue {ChannelName} with routing key {RoutingKeys} via exchange {ExchangeName} on subscription {URL}")]
            public static partial void PreparingToRetrieveMessage(ILogger logger, string channelName, string routingKeys, string exchangeName, string url);

            [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Received message from queue {ChannelName} with routing key {RoutingKeys} via exchange {ExchangeName} on subscription {URL}, message: {Request}")]
            public static partial void ReceivedMessage(ILogger logger, string channelName, string routingKeys, string exchangeName, string url, string request);

            [LoggerMessage(LogLevel.Information, "RmqMessageConsumer: Created rabbitmq channel {ConsumerNumber} for queue {ChannelName} with routing key/s {RoutingKeys} via exchange {ExchangeName} on subscription {URL}")]
            public static partial void CreatedChannel(ILogger logger, long consumerNumber, string channelName, string routingKeys, string exchangeName, string url);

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
}


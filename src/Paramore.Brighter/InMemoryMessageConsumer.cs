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
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter;

/// <summary>
/// An in memory consumer that reads from the Internal Bus. Mostly used for testing. Can be used with <see cref="InMemoryMessageProducer"/>
/// and <see cref="Paramore.Brighter.InternalBus"/> to provide an in-memory message bus for a modular monolith.
/// If you set an ackTimeout then the consumer will requeue the message if it is not acknowledged
/// within the timeout. This is controlled by a background thread that checks the messages in the locked list
/// and re-queues them if they have been locked for longer than the timeout.
/// </summary>
public sealed class InMemoryMessageConsumer : IAmAMessageConsumerSync, IAmAMessageConsumerAsync, IHaveAMessagingSystem
{
    /// <inheritdoc />
    public MessagingSystem MessagingSystem => MessagingSystem.InternalBus;

    private readonly ConcurrentDictionary<string, LockedMessage> _lockedMessages = new();
    // Deliveries the ack timeout has already put back on the bus. A late Acknowledge, Nack, Reject or Requeue of
    // the same delivery must not settle it a second time.
    private readonly ConcurrentDictionary<string, byte> _expiredDeliveries = new();
    private readonly RoutingKey _topic;
    private readonly RoutingKey? _deadLetterTopic;
    private readonly RoutingKey? _invalidMessageTopic;
    private readonly InternalBus _bus;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ackTimeout;
    private readonly ITimer _lockTimer;
    private readonly IAmAMessageScheduler? _scheduler;
    private InMemoryMessageProducer? _requeueProducer;
    private volatile bool _requeueProducerInitialized;
    private object? _requeueProducerLock;

    /// <summary>
    /// An in memory consumer that reads from the Internal Bus. Mostly used for testing. Can be used with <see cref="InMemoryMessageProducer"/>
    /// and <see cref="Paramore.Brighter.InternalBus"/> to provide an in-memory message bus for a modular monolith.
    /// If you set an <paramref name="ackTimeout"/> then the consumer will requeue the message if it is not acknowledged
    /// within the timeout. This is controlled by a background thread that checks the messages in the locked list
    /// and requeues them if they have been locked for longer than the timeout.
    /// </summary>
    /// <remarks>
    /// If an <see cref="invalidMessageTopic"/> is not provided but a <see cref="deadLetterTopic"/> is, then we will treat
    /// the <see cref="deadLetterTopic"/> as the topic for invalid messages
    /// </remarks>
    /// <param name="topic">The <see cref="Paramore.Brighter.RoutingKey"/> that we want to consume from</param>
    /// <param name="bus">The <see cref="Paramore.Brighter.InternalBus"/> that we want to read the messages from</param>
    /// <param name="timeProvider">Allows us to use a timer that can be controlled from tests</param>
    /// <param name="deadLetterTopic">If a dead letter channel is required, then provide a topic to use</param>
    /// <param name="invalidMessageTopic">If an invalid message channel is required, then provide a topic to use</param>
    /// <param name="ackTimeout">The period before we requeue an unacknowledged message; defaults to -1ms or infinite</param>
    /// <param name="scheduler">Optional scheduler for delayed requeue operations</param>
    public InMemoryMessageConsumer(RoutingKey topic,
        InternalBus bus,
        TimeProvider timeProvider,
        RoutingKey? deadLetterTopic = null,
        RoutingKey? invalidMessageTopic = null,
        TimeSpan? ackTimeout = null,
        IAmAMessageScheduler? scheduler = null)
    {
        _topic = topic;
        _deadLetterTopic = deadLetterTopic;
        _invalidMessageTopic = invalidMessageTopic;
        _bus = bus;
        _timeProvider = timeProvider;
        _scheduler = scheduler;
        ackTimeout ??= TimeSpan.FromMilliseconds(-1);
        _ackTimeout = ackTimeout.Value;

        _lockTimer = _timeProvider.CreateTimer(
            _ => CheckLockedMessages(),
            null,
            _ackTimeout,
            _ackTimeout
        );

    }
    
    /// <summary>
    /// Disposes of the consumer, will remove timers, producers, etc.
    /// </summary>
    ~InMemoryMessageConsumer()
    {
        _lockTimer.Dispose();
    }


    /// <summary>
    /// Acknowledges the specified message.
    /// </summary>
    /// <remarks>
    /// When a message is acknowledged, another consumer should not process it
    /// </remarks>
    /// <param name="message">The<see cref="Message"/> to acknowledged</param>
    public void Acknowledge(Message message)
    {
        Claim(message);
    }

    /// <summary>
    /// Acknowledges the specified message.
    /// We use Task.Run here to emulate async
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">Cancel the acknowledgement</param>
    public async Task AcknowledgeAsync(Message message, CancellationToken cancellationToken = default)
    {
        await Task.Run(() => Acknowledge(message), cancellationToken);
    }
  
    /// <summary>
    /// Nacks the specified message, removing it from the locked messages and re-enqueuing it to the bus
    /// so it is immediately available for redelivery.
    /// </summary>
    /// <remarks>
    /// When a bounded bus is full the delivery is locked again instead of blocking; the ack timeout
    /// puts it back on the bus once space exists.
    /// </remarks>
    /// <param name="message">The <see cref="Message"/> to nack</param>
    public void Nack(Message message)
    {
        if (!Claim(message))
            return;

        TryRequeueForRedelivery(message);
    }

    /// <summary>
    /// Nacks the specified message, removing it from the locked messages and re-enqueuing it to the bus
    /// so it is immediately available for redelivery.
    /// </summary>
    /// <param name="message">The <see cref="Message"/> to nack</param>
    /// <param name="cancellationToken">Cancel the nack operation</param>
    public async Task NackAsync(Message message, CancellationToken cancellationToken = default)
    {
        await Task.Run(() => Nack(message), cancellationToken);
    }

    /// <summary>
    /// Purges the specified queue name.
    /// </summary>
    public void Purge()
    {
        Message message;
        do {
            message = _bus.Dequeue(_topic);
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
        } while (message.Header.MessageType != MessageType.MT_NONE);
#pragma warning restore CS0618
    }
    
    /// <summary>
    /// Purges the specified queue name.
    /// We use Task.Run here to emulate async
    /// </summary>
    /// <param name="cancellationToken">Cancel the purge</param>
    public async Task PurgeAsync(CancellationToken cancellationToken = default)
    {
        await Task.Run(() => Purge(), cancellationToken);
    }

    /// <summary>
    /// Receives the specified queue name.
    /// An abstraction over a third-party messaging library. Used to read messages from the broker and to acknowledge the processing of those messages or requeue them.
    /// Used by a <see cref="Paramore.Brighter.Channel"/> to provide access to a third-party message queue.
    /// </summary>
    /// <param name="timeOut">The <see cref="TimeSpan"/> timeout</param>
    /// <returns>An array of Messages from middleware</returns>
    public Message[] Receive(TimeSpan? timeOut = null)
    {
        timeOut ??= TimeSpan.FromSeconds(1);
        
        var messages = new[] {_bus.Dequeue(_topic, timeOut)};
        foreach (var message in messages)
        {
            //don't lock empty messages
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
            if (message.Header.MessageType == MessageType.MT_NONE)
#pragma warning restore CS0618
                continue;
            Lock(message);
        }

        return messages;
    }

    /// <summary>
    /// Receives the specified queue name.
    /// An abstraction over a third-party messaging library. Used to read messages from the broker and to acknowledge the processing of those messages or requeue them.
    /// Used by a <see cref="Paramore.Brighter.Channel"/> to provide access to a third-party message queue.
    /// We use Task.Run here to emulate async 
    /// </summary>
    /// <param name="timeOut">The <see cref="TimeSpan"/> timeout</param>
    /// <param name="cancellationToken">Cancel in the receive operation</param>
    /// <returns>An array of Messages from middleware</returns>
    public Task<Message[]> ReceiveAsync(TimeSpan? timeOut = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Receive(timeOut), cancellationToken);
    }
    
      /// <summary>
    /// Rejects the specified message.
    /// </summary>
    /// When a message is rejected, another consumer should not process it. If there is a dead letter, or invalid
    /// message channel, the message should be forwarded to it
    /// <param name="message">The <see cref="Message"/> to reject</param>
    /// <param name="reason">The <see cref="MessageRejectionReason"/> that explains why we rejected the message</param>
    /// <returns>True if the message has been removed from the channel, false otherwise</returns>
    public bool Reject(Message message, MessageRejectionReason? reason = null)
    {
        if (!Claim(message))
            return false;

        var destination = reason?.RejectionReason switch
        {
            RejectionReason.Unacceptable => _invalidMessageTopic ?? _deadLetterTopic,
            RejectionReason.DeliveryError or null => _deadLetterTopic,
            _ => message.Header.Topic
        };

        if (destination is null) return true;

        // Route a copy: the message is shared with whatever delivery of it is still in flight.
        var rejected = message.CopyForDelivery();
        rejected.Header.Topic = destination;

        return TryRequeueForRedelivery(rejected);
    }

    /// <summary>
    /// Rejects the specified message.
    /// </summary>
    /// When a message is rejected, another consumer should not process it. If there is a dead letter, or invalid
    /// message channel, the message should be forwarded to it
    /// <param name="message">The <see cref="Message"/> to reject</param>
    /// <param name="reason">The <see cref="MessageRejectionReason"/> that explains why we rejected the message</param>
    /// <param name="cancellationToken">Cancels the rejection</param>
    /// <returns>True if the message has been removed from the channel, false otherwise</returns>
    public async Task<bool> RejectAsync(Message message, MessageRejectionReason? reason = null, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => Reject(message, reason), cancellationToken);
    }

    /// <summary>
    /// Requeues the specified message.
    /// When a scheduler is configured and timeout is greater than zero, delegates to producer's SendWithDelay
    /// which uses the scheduler for delayed delivery.
    /// </summary>
    /// <param name="message">The message to requeue</param>
    /// <param name="timeOut">Time span to delay delivery of the message. Defaults to 0ms</param>
    /// <returns>True if the message should be acked, false otherwise</returns>
    /// <exception cref="ConfigurationException">Thrown when a delay is requested but no scheduler is configured.</exception>
    /// <remarks>The requeue method will use the topic of the first message that it receives to create a producer, and use that to requeue</remarks>
    public bool Requeue(Message message, TimeSpan? timeOut = null)
    {
        timeOut ??= TimeSpan.Zero;

        if (timeOut <= TimeSpan.Zero)
            return RequeueNoDelay(message);

        // Use producer delegation when scheduler is configured
        if (_scheduler != null)
        {
            if (!Claim(message))
                return false;

            try
            {
                EnsureProducer(message.Header.Topic);
                _requeueProducer!.SendWithDelay(message, timeOut);
                return true;
            }
            catch
            {
                Lock(message);
                throw;
            }
        }

        throw new ConfigurationException($"Cannot requeue {message.Id} with delay; no scheduler is configured. Configure a scheduler via MessageSchedulerFactory in IAmProducersConfiguration.");

    }

    /// <summary>
    /// Requeues the specified message.
    /// When a scheduler is configured and timeout is greater than zero, delegates to producer's SendWithDelayAsync
    /// which uses the async scheduler for delayed delivery.
    /// </summary>
    /// <param name="message">The message to requeue</param>
    /// <param name="timeOut">Time span to delay delivery of the message. Defaults to 0ms</param>
    /// <param name="cancellationToken">Allows the asynchronous operation to be cancelled</param>
    /// <returns>True if the message should be acked, false otherwise</returns>
    /// <exception cref="ConfigurationException">Thrown when a delay is requested but no scheduler is configured.</exception>
    /// <remarks>The requeue method will use the topic of the first message that it receives to create a producer, and use that to requeue</remarks>
    public async Task<bool> RequeueAsync(Message message, TimeSpan? timeOut = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        timeOut ??= TimeSpan.Zero;

        if (timeOut <= TimeSpan.Zero)
            return RequeueNoDelay(message);

        // Use producer delegation when scheduler is configured
        if (_scheduler != null)
        {
            if (!Claim(message))
                return false;

            try
            {
                EnsureProducer(message.Header.Topic);
                await _requeueProducer!.SendWithDelayAsync(message, timeOut, cancellationToken);
                return true;
            }
            catch
            {
                Lock(message);
                throw;
            }
        }

        throw new ConfigurationException($"Cannot requeue {message.Id} with delay; no scheduler is configured. Configure a scheduler via MessageSchedulerFactory in IAmProducersConfiguration."); 
    }

    /// <inheritdoc cref="IDisposable"/>
    public void Dispose()
    {
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc cref="IAsyncDisposable"/> 
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this); 
    }
    

    private void CheckLockedMessages()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var lockedMessage in _lockedMessages)
        {
            if (now - lockedMessage.Value.LockedAt > _ackTimeout)
            {
                ExpireDelivery(lockedMessage);
            }
        }
    }

    private void DisposeCore()
    {
        _lockTimer.Dispose();
        _requeueProducer?.Dispose();
    }

    private async ValueTask DisposeAsyncCore()
    {
        await _lockTimer.DisposeAsync().ConfigureAwait(false);
        if (_requeueProducer != null) await _requeueProducer.DisposeAsync().ConfigureAwait(false);
    }

    private void EnsureProducer(RoutingKey topic)
    {
#pragma warning disable CS0420 // LazyInitializer handles the memory barrier for the volatile field
        LazyInitializer.EnsureInitialized(ref _requeueProducer, ref _requeueProducerInitialized,
            ref _requeueProducerLock, () => new InMemoryMessageProducer(_bus, new Publication { Topic = topic })
            {
                Scheduler = _scheduler
            });
#pragma warning restore CS0420
    }
    
    private bool RequeueNoDelay(Message message)
    {
        //--allow requeue even if not from locked msg in bus, but not a delivery the ack timeout already requeued
        if (!Claim(message))
            return false;

        return TryRequeueForRedelivery(message);
    }

    /// <summary>
    /// The wait a requeue gives a full bounded bus before giving up. Only the consumer's own
    /// pipeline reliably frees the slots it holds, so a longer wait would just stall the pump or
    /// the lock timer; when the wait runs out the delivery keeps its lock and the ack timeout
    /// requeues it once space exists.
    /// </summary>
    private static readonly TimeSpan RequeueBusWait = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Puts a message the consumer already holds back on the bus without waiting on capacity
    /// indefinitely. A requeue that waits for space waits for this very pipeline to drain the bus,
    /// which on a full bounded bus is the caller itself — blocking the pump or lock timer forever
    /// (see issue #4845). When the bus does not take the message the delivery is locked again, so
    /// the ack timeout (or a later requeue attempt) can put it back.
    /// </summary>
    /// <param name="message">The message to place back on the bus</param>
    /// <returns>True when the message is on the bus, false when the bus stayed full</returns>
    private bool TryRequeueForRedelivery(Message message)
    {
        if (_bus.TryEnqueue(message, RequeueBusWait))
            return true;

        Lock(message);
        return false;
    }

    private void Lock(Message message)
    {
        _expiredDeliveries.TryRemove(message.Id.Value, out _);
        _lockedMessages.TryAdd(message.Id.Value, new LockedMessage(message, _timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// Takes the delivery of a message away from the ack timeout. Returns false when the timeout has already put
    /// the delivery back on the bus, so the caller must not settle it again. A message that was never locked
    /// here is still accepted.
    /// </summary>
    private bool Claim(Message message)
    {
        var key = message.Id.Value;
        if (_lockedMessages.TryRemove(key, out _))
            return true;

        return !_expiredDeliveries.TryRemove(key, out _);
    }

    private void ExpireDelivery(KeyValuePair<string, LockedMessage> delivery)
    {
        // Mark first, so a caller that finds the lock gone also finds why.
        _expiredDeliveries[delivery.Key] = 0;
        if (!TryRemoveLock(delivery))
        {
            // Settled by the consumer in the meantime: nothing to requeue.
            _expiredDeliveries.TryRemove(delivery.Key, out _);
            return;
        }

        if (_bus.TryEnqueue(delivery.Value.Message, RequeueBusWait))
            return;

        // The bus is still full: hand the delivery its lock back so the next timer tick retries,
        // and clear the expired marker so a late settle can still claim it.
        _expiredDeliveries.TryRemove(delivery.Key, out _);
        _lockedMessages.TryAdd(delivery.Key, delivery.Value);
    }

    private bool TryRemoveLock(KeyValuePair<string, LockedMessage> delivery)
    {
#if NETSTANDARD2_0
        // ConcurrentDictionary has no atomic key-and-value removal here; ICollection offers it.
        return ((ICollection<KeyValuePair<string, LockedMessage>>)_lockedMessages).Remove(delivery);
#else
        return _lockedMessages.TryRemove(delivery);
#endif
    }

    private sealed record LockedMessage(Message Message, DateTimeOffset LockedAt);

}

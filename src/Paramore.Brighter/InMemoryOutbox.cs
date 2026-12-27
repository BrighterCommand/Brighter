#region Licence

/* The MIT License (MIT)
Copyright © 2015 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

/*
 * NOTE:
 * Design inspired by MS System.Extensions.Caching.Memory.MemoryCache
 */

#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter
{
    /// <summary>
    /// An outbox entry - a message that we want to send
    /// </summary>
    public class OutboxEntry(Message message) : IHaveABoxWriteTime
    {
        /// <summary>
        /// When was the message added to the outbox
        /// </summary>
        public DateTimeOffset WriteTime { get; set; }

        /// <summary>
        /// When was the message sent to the middleware
        /// </summary>
        public DateTimeOffset TimeFlushed { get; set; }

        /// <summary>
        /// The message to be dispatched
        /// </summary>
        public Message Message { get; } = message;

        /// <summary>
        /// The causation id linking this outbox entry to the inbox entry whose handling produced it. Null when
        /// no causation id was supplied. Used to replay the messages of a causation on inbox duplicate detection.
        /// </summary>
        public string? CausationId { get; set; }
    }


    /// <summary>
    /// In order to provide reliability for messages sent over a <a href="http://parlab.eecs.berkeley.edu/wiki/_media/patterns/taskqueue.pdf">Task Queue</a> we
    /// store the message into a Outbox to allow later replay of those messages in the event of failure. We automatically copy any posted message into the store
    /// This class is intended to be thread-safe, so you can use one InMemoryOutbox across multiple performers. However, the state is not global i.e. static
    /// so you can use multiple instances safely as well.
    /// <para>
    /// Note: <see cref="InMemoryBox{T}.EntryLimit"/> and expiry only govern <b>dispatched</b> messages
    /// (those whose <see cref="OutboxEntry.TimeFlushed"/> has been set). Undispatched messages are never
    /// removed by compaction or expiry, so a stalled or slow broker combined with a high write rate will
    /// continue to grow memory until <see cref="IAmProducersConfiguration.MaxOutStandingMessages"/> trips.
    /// </para>
    /// </summary>
#pragma warning disable CS0618
    public class InMemoryOutbox : InMemoryBox<OutboxEntry>, IAmAnOutboxSync<Message, CommittableTransaction>, IAmAnOutboxAsync<Message, CommittableTransaction>, IAmACausationTrackingOutbox, IAmATopicCountingOutbox
#pragma warning restore CS0618
    {
        private const int MAX_TOPIC_AGE_DAYS = 365;

        private readonly TimeProvider _timeProvider;
        private readonly InstrumentationOptions _instrumentationOptions;

        /// <summary>
        /// In order to provide reliability for messages sent over a <a href="http://parlab.eecs.berkeley.edu/wiki/_media/patterns/taskqueue.pdf">Task Queue</a> we
        /// store the message into a Outbox to allow later replay of those messages in the event of failure. We automatically copy any posted message into the store
        /// This class is intended to be thread-safe, so you can use one InMemoryOutbox across multiple performers. However, the state is not global i.e. static
        /// so you can use multiple instances safely as well
        /// </summary>
        /// <param name="timeProvider">Provides the time on demand</param>
        /// <param name="instrumentationOptions">The verbosity with which we provide telemetry</param>
        public InMemoryOutbox(TimeProvider timeProvider, InstrumentationOptions instrumentationOptions = InstrumentationOptions.All) 
            : base(timeProvider)
        {
            _timeProvider = timeProvider;
            _instrumentationOptions = instrumentationOptions;
        }

        /// <summary>
        /// If false we the default thread synchronization context to run any continuation, if true we re-use the original synchronization context.
        /// Default to false unless you know that you need true, as you risk deadlocks with the originating thread if you Wait
        /// or access the Result or otherwise block. You may need the originating synchronization context if you need to access thread specific storage
        /// such as HTTPContext
        /// </summary>
        /// <value><c>true</c> if [continue on captured context]; otherwise, <c>false</c>.</value>
        public bool ContinueOnCapturedContext { get; set; }

        /// <summary>
        /// The Tracer that we want to use to capture telemetry
        /// We inject this so that we can use the same tracer as the calling application
        /// You do not need to set this property as we will set it when setting up the External Service Bus
        /// </summary>
        public IAmABrighterTracer? Tracer { private get; set; }

        /// <summary>
        /// Adds the specified message
        /// </summary>
        /// <param name="message">The message to add to the Outbox</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">How long in ms to wait; -1 forever (default -1)</param>
        /// <param name="transactionProvider">This is not used for the In Memory Outbox.</param>
        public void Add(
            Message message,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null
        )
        {
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.Add, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                ClearExpiredMessages();
                EnforceCapacityLimit();

                Requests.TryAdd(message.Id.Value, new OutboxEntry(message)
                {
                    WriteTime = _timeProvider.GetUtcNow(),
                    CausationId = ReadCausationId(requestContext)
                });
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Adds the specified messages
        /// </summary>
        /// <param name="messages">The messages to add to the Outbox</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">How long to wait in ms; -1 = forever (default -1)</param>
        /// <param name="transactionProvider">This is not used for the In Memory Outbox.</param>
        public void Add(
            IEnumerable<Message> messages,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null
        )
        {
            foreach (Message message in messages)
            {
                Add(message, requestContext, outBoxTimeout, transactionProvider);
            }
        }

        /// <summary>
        /// Adds the specified message
        /// </summary>
        /// <param name="message">The messages to add to the Outbox</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">How long to wait in ms; -1 = forever (default -1)</param>
        /// <param name="transactionProvider">This is not used for the In Memory Outbox.</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public Task AddAsync(
            Message message,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: As we call Add, don't create telemetry here

            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            Add(message, requestContext);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Adds the specified messages
        /// </summary>
        /// <param name="messages">The messages to add to the Outbox</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="outBoxTimeout">How long to wait in ms; -1 = forever (default -1)</param>
        /// <param name="transactionProvider">This is not used for the In Memory Outbox.</param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public Task AddAsync(
            IEnumerable<Message> messages,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: As we call Add, don't create telemetry here
            
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            foreach (Message message in messages)
            {
                Add(message, requestContext, outBoxTimeout);
            }

            tcs.SetResult(new object());
            return tcs.Task;
        }

        /// <summary>
        /// Delete the specified messages from the Outbox
        /// </summary>
        /// <param name="messageIds">The messages to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>           
        /// <param name="args"></param>
        public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
        {
            foreach (var messageId in messageIds)
            {
                Delete(messageId);
            }
        }

       /// <summary>
        /// Deletes the messages from the Outbox
        /// </summary>
        /// <param name="messageIds">The ids of the messages to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>           
        /// <param name="args">Additional arguments needed to find a message, if any</param>
        /// <param name="cancellationToken">A cancellation token for the ongoing asynchronous operation</param>
        /// <returns></returns>
        public Task DeleteAsync(
            Id[] messageIds,
            RequestContext requestContext,
            Dictionary<string, object>? args,
            CancellationToken cancellationToken = default)
        {
            Delete(messageIds, requestContext, args);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Get the messages that have been marked as flushed in the store
        /// </summary>
        /// <param name="dispatchedSince">How long ago would the message have been dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="pageSize">How many messages in a page</param>
        /// <param name="pageNumber">Which page of messages to get</param>
        /// <param name="outBoxTimeout"></param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>A list of dispatched messages</returns>
        public IEnumerable<Message> DispatchedMessages(
            TimeSpan dispatchedSince,
            RequestContext requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null)
        {
            ClearExpiredMessages();
            
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.DispatchedMessages, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                var now = _timeProvider.GetUtcNow();
                var age = now - dispatchedSince;
                return Requests.Values
                    .Where(oe => WasDispatchedBy(oe.TimeFlushed, age))
                    .OrderBy(oe => oe.Message.Header.TimeStamp)
                    .ThenBy(oe => oe.Message.Id.Value, StringComparer.Ordinal)
                    .Skip((int)Math.Min(((long)pageNumber - 1) * pageSize, int.MaxValue))
                    .Take(pageSize)
                    .Select(oe => oe.Message).ToArray();
            }
            finally
            {
                Tracer?.EndSpan(span);
            }        
        }

        /// <summary>
        /// Get the messages that have been marked as flushed in the store
        /// </summary>
        /// <param name="dispatchedSince">How long ago would the message have been dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="pageSize">How many messages in a page</param>
        /// <param name="pageNumber">Which page of messages to get</param>
        /// <param name="outboxTimeout"></param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">A cancellation token for the async operation</param>
        public Task<IEnumerable<Message>> DispatchedMessagesAsync(TimeSpan dispatchedSince,
            RequestContext requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outboxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: As we call DispatchedMessages, don't create telemetry here
            
            return Task.FromResult(DispatchedMessages(dispatchedSince, requestContext, pageSize, pageNumber,
                outboxTimeout,
                args));
        }

        /// <summary>
        /// Gets the specified message
        /// </summary>
        /// <param name="messageId">The id of the message to get</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <returns>The message</returns>
        public Message Get(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
            Dictionary<string, object>? args = null)
        {
            ClearExpiredMessages();
            
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.Get, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                return Requests.TryGetValue(messageId.Value, out OutboxEntry? entry) ? entry.Message : new Message();
            }
            finally
            {
               Tracer?.EndSpan(span); 
            }
        }

        /// <inheritdoc />
        public IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, int outBoxTimeout = -1,
            Dictionary<string, object>? args = null)
        {
            ClearExpiredMessages();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.Get, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                return messageIds
                    .Select(id => Requests.TryGetValue(id.Value, out OutboxEntry? entry) ? entry.Message : null)
                    .Where(msg => msg != null)
                    .Select(msg => msg!);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Gets the specified message
        /// </summary>
        /// <param name="messageId"></param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="outBoxTimeout"></param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <param name="cancellationToken">A cancellation token for the async operation</param>
        /// <returns></returns>
        public Task<Message> GetAsync(
            Id messageId,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method
            
            var tcs = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            var command = Get(messageId, requestContext, outBoxTimeout);

            tcs.SetResult(command);
            return tcs.Task;
        }

        /// <inheritdoc />
        public Task<IEnumerable<Message>> GetAsync(
            IEnumerable<Id> messageIds,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method
            
            var tcs = new TaskCompletionSource<IEnumerable<Message>>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }
            var messages = Get(messageIds, requestContext, outBoxTimeout);
            tcs.SetResult(messages);
            return tcs.Task;
        }

        /// <summary>
        /// Mark the message as dispatched
        /// </summary>
        /// <param name="id">The message to mark as dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="dispatchedAt">The time to mark as the dispatch time</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <param name="cancellationToken">A cancellation token for the async operation</param>
        public Task MarkDispatchedAsync(
            Id id,
            RequestContext requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method
            
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            MarkDispatched(id, requestContext, dispatchedAt);

            tcs.SetResult(new object());

            return tcs.Task;
        }

        /// <summary>
        /// Mark the messages as dispatched
        /// </summary>
        /// <param name="ids">The messages to mark as dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="dispatchedAt">The time to mark as the dispatch time</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <param name="cancellationToken">A cancellation token for the async operation</param>
        public Task MarkDispatchedAsync(
            IEnumerable<Id> ids,
            RequestContext requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method
            
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);

            ids.Each((id) => MarkDispatched(id, requestContext, dispatchedAt));

            tcs.SetResult(new object());

            return tcs.Task;
        }


        /// <summary>
        /// Mark the message as dispatched
        /// </summary>
        /// <param name="id">The message to mark as dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="dispatchedAt">The time that the message was dispatched</param>
        /// <param name="args">Allows passing arbitrary arguments for searching for a message - not used</param>
        public void MarkDispatched(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null)
        {
            ClearExpiredMessages();
            
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.MarkDispatched, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                if (Requests.TryGetValue(id.Value, out OutboxEntry? entry))
                {
                    entry.TimeFlushed = dispatchedAt ?? _timeProvider.GetUtcNow();
                }
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Messages still outstanding in the Outbox because their timestamp
        /// </summary>
        /// <param name="dispatchedSince">How many seconds since the message was sent do we wait to declare it outstanding</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="pageSize">The number of messages to return on a page</param>
        /// <param name="pageNumber">The page number to return</param>
        /// <param name="trippedTopics">Collection of tripped topics to filter out</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>Outstanding Messages</returns>
        /// <exception cref="ArgumentException">The <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/> entry of <paramref name="args"/> has more than one topic.</exception>
        public IEnumerable<Message> OutstandingMessages(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            IEnumerable<RoutingKey>? trippedTopics = null,
            Dictionary<string, object>? args = null
        )
        {
            trippedTopics ??= [];
            var onlyExpiredMaxAges = MaxAgesUnder(OutboxMaxAges.OnlyExpiredArgsKey, args);
            CheckOnlyExpiredHasOneTopic(onlyExpiredMaxAges, nameof(args));

            ClearExpiredMessages();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.OutStandingMessages,
                    InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var now = _timeProvider.GetUtcNow();
                if (HasCutoffBeforeTheEarliestTime(onlyExpiredMaxAges, now))
                    return [];

                var sentBefore = now - dispatchedSince;
                var maxAgesToExclude = MaxAgesUnder(OutboxMaxAges.ExcludeExpiredArgsKey, args);
                var outstandingMessages = Requests.Values
                    .OrderBy(oe => oe.Message.Header.TimeStamp)
                    .ThenBy(oe => oe.Message.Id.Value, StringComparer.Ordinal)
                    .Where(oe => 
                        oe.TimeFlushed == DateTimeOffset.MinValue 
                        && oe.WriteTime <= sentBefore
                        && !trippedTopics.Contains(oe.Message.Header.Topic)
                        && !IsPastMaxAge(oe.Message, maxAgesToExclude, now)
                        && (onlyExpiredMaxAges is null || IsPastMaxAge(oe.Message, onlyExpiredMaxAges, now)))
                    .Skip((int)Math.Min(((long)pageNumber - 1) * pageSize, int.MaxValue))
                    .Take(pageSize)
                    .Select(oe => oe.Message).ToArray();
                return outstandingMessages;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// A list of outstanding messages
        /// </summary>
        /// <param name="dispatchedSince">The age of the message in milliseconds</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>       
        /// <param name="pageSize">The number of messages to return on a page</param>
        /// <param name="pageNumber">The page to return</param>
        /// <param name="trippedTopics">Collection of tripped topics to filter out</param>
        /// <param name="args">Additional arguments needed to find a message, if any</param>
        /// <param name="cancellationToken">A cancellation token for the ongoing asynchronous operation</param>
        /// <returns></returns>
        /// <exception cref="ArgumentException">The <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/> entry of <paramref name="args"/> has more than one topic.</exception>
        public Task<IEnumerable<Message>> OutstandingMessagesAsync(
            TimeSpan dispatchedSince,
            RequestContext requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            IEnumerable<RoutingKey>? trippedTopics = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method
            
            var tcs = new TaskCompletionSource<IEnumerable<Message>>(TaskCreationOptions.RunContinuationsAsynchronously);

            tcs.SetResult(OutstandingMessages(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args));

            return tcs.Task;
        }

        /// <inheritdoc/>
        public int GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext? requestContext, int maxCount = 100, Dictionary<string, object>? args = null)
        {
            ClearExpiredMessages();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.OutStandingMessageCount,
                    InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var now = _timeProvider.GetUtcNow();
                var sentBefore = now - dispatchedSince;
                var outstandingMessageCount = Requests
                    .Where(entry =>
                        entry.Value.TimeFlushed == DateTimeOffset.MinValue
                        && entry.Value.WriteTime <= sentBefore)
                    .Take(maxCount)
                    .Count();
                return outstandingMessageCount;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public Task<int> GetOutstandingMessageCountAsync(TimeSpan dispatchedSince, RequestContext? requestContext, int maxCount = 100, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        {
            //NOTE: We don't create a span here as we just call the sync method

            var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

            tcs.SetResult(GetOutstandingMessageCount(dispatchedSince, requestContext, maxCount, args));

            return tcs.Task;
        }

        /// <inheritdoc/>
        public Task<IReadOnlyDictionary<RoutingKey, int>> GetOutstandingMessageCountsByTopicAsync(
            IReadOnlyDictionary<RoutingKey, TimeSpan> dispatchedSinceByTopic,
            RequestContext? requestContext,
            int maxCountPerTopic,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            if (dispatchedSinceByTopic is null) throw new ArgumentNullException(nameof(dispatchedSinceByTopic));
            if (maxCountPerTopic < 1)
                throw new ArgumentOutOfRangeException(nameof(maxCountPerTopic), maxCountPerTopic, "The ceiling per topic must be at least 1.");
            CheckRequestedTopics(dispatchedSinceByTopic);

            var tcs = new TaskCompletionSource<IReadOnlyDictionary<RoutingKey, int>>(TaskCreationOptions.RunContinuationsAsynchronously);

            tcs.SetResult(GetOutstandingMessageCountsByTopic(dispatchedSinceByTopic, requestContext, maxCountPerTopic));

            return tcs.Task;
        }

        private static void CheckOnlyExpiredHasOneTopic(OutboxMaxAges? onlyExpiredMaxAges, string argsName)
        {
            if (onlyExpiredMaxAges?.ByTopic.Count > 1)
                throw new ArgumentException($"The {OutboxMaxAges.OnlyExpiredArgsKey} entry accepts only one topic.", argsName);
        }

        private static void CheckRequestedTopics(IReadOnlyDictionary<RoutingKey, TimeSpan> dispatchedSinceByTopic)
        {
            foreach (var request in dispatchedSinceByTopic)
            {
                if (RoutingKey.IsNullOrEmpty(request.Key))
                    throw new ArgumentException("A requested topic is null or empty.", nameof(dispatchedSinceByTopic));
                if (request.Value <= TimeSpan.Zero || request.Value > TimeSpan.FromDays(MAX_TOPIC_AGE_DAYS))
                    throw new ArgumentException(
                        $"The age requested for topic {request.Key} must be greater than zero and no greater than {MAX_TOPIC_AGE_DAYS} days.",
                        nameof(dispatchedSinceByTopic));
            }
        }

        private Dictionary<RoutingKey, int> GetOutstandingMessageCountsByTopic(
            IReadOnlyDictionary<RoutingKey, TimeSpan> dispatchedSinceByTopic,
            RequestContext? requestContext,
            int maxCountPerTopic)
        {
            ClearExpiredMessages();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.OutStandingMessageCount,
                    InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var counts = dispatchedSinceByTopic.Keys.ToDictionary(topic => topic, _ => 0);
                foreach (var topic in StaleMessageTopics(dispatchedSinceByTopic, _timeProvider.GetUtcNow()))
                {
                    if (counts[topic] < maxCountPerTopic)
                        counts[topic]++;
                }

                return counts;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        private IEnumerable<RoutingKey> StaleMessageTopics(IReadOnlyDictionary<RoutingKey, TimeSpan> dispatchedSinceByTopic, DateTimeOffset now)
        {
            return Requests
                .Where(entry =>
                    entry.Value.TimeFlushed == DateTimeOffset.MinValue
                    && dispatchedSinceByTopic.TryGetValue(entry.Value.Message.Header.Topic, out var dispatchedSince)
                    && entry.Value.WriteTime <= now - dispatchedSince)
                .Select(entry => entry.Value.Message.Header.Topic);
        }

        protected override void RemoveExpiredMessages(DateTimeOffset now)
        {
            foreach (var entry in Requests)
            {
                RemoveIf(entry, timeFlushed => HasExpired(timeFlushed, now));
            }
        }

        // Shares the entry's lock with ReplayCausation, so a replay lands either before the check, which keeps the
        // entry, or after the removal. Matches on the entry as well as the key, so a re-added message is kept.
        private void RemoveIf(KeyValuePair<string, OutboxEntry> entry, Func<DateTimeOffset, bool> canRemove)
        {
            lock (entry.Value)
            {
                if (canRemove(entry.Value.TimeFlushed))
                    ((ICollection<KeyValuePair<string, OutboxEntry>>)Requests).Remove(entry);
            }
        }

        private bool HasExpired(DateTimeOffset timeFlushed, DateTimeOffset now) =>
            timeFlushed != DateTimeOffset.MinValue && (now - timeFlushed) >= EntryTimeToLive;

        private static bool WasDispatchedBy(DateTimeOffset timeFlushed, DateTimeOffset cutoff) =>
            timeFlushed != DateTimeOffset.MinValue && timeFlushed <= cutoff;

        protected override void Compact(int entriesToRemove)
        {
            var removalList =
                Requests
                    .Select(entry => (Entry: entry, entry.Value.TimeFlushed))
                    .Where(candidate => candidate.TimeFlushed != DateTimeOffset.MinValue)
                    .OrderBy(candidate => candidate.TimeFlushed)
                    .Take(entriesToRemove)
                    .Select(candidate => candidate.Entry);

            foreach (var entry in removalList)
            {
                RemoveIf(entry, timeFlushed => timeFlushed != DateTimeOffset.MinValue);
            }
        }

        private void Delete(Id messageId, RequestContext? requestContext = null)
        {
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.Delete, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                Requests.TryRemove(messageId.Value, out _);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc />
        public bool SupportsCausationTracking() => true;

        /// <inheritdoc />
        public Task<bool> SupportsCausationTrackingAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        /// <inheritdoc />
        public bool ReplayCausation(string causationId, RequestContext? requestContext,
            Dictionary<string, object>? args = null)
        {
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Brighter, InMemoryAttributes.OutboxDbName, BoxDbOperation.Replay, InMemoryAttributes.DbTable),
                requestContext?.Span,
                options: _instrumentationOptions
            );

            try
            {
                foreach (var entry in Requests.Values.Where(entry => entry.CausationId == causationId))
                {
                    lock (entry)
                    {
                        entry.TimeFlushed = DateTimeOffset.MinValue;
                    }
                }

                // The in-memory store always supports causation tracking, so the replay is always performed.
                return true;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc />
        public Task<bool> ReplayCausationAsync(string causationId, RequestContext? requestContext,
            Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        {
            // Note: Don't create a span here - we call the sync method behind the scenes
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            var replayed = ReplayCausation(causationId, requestContext, args);

            tcs.SetResult(replayed);
            return tcs.Task;
        }

        // Reads the causation id from the request context bag, if present
        private static string? ReadCausationId(RequestContext? requestContext)
            => requestContext?.Bag.TryGetValue(RequestContextBagNames.CausationId, out var value) == true
                ? value as string
                : null;

        private static OutboxMaxAges? MaxAgesUnder(string argsKey, Dictionary<string, object>? args) =>
            args is not null && args.TryGetValue(argsKey, out var maxAges)
                ? maxAges as OutboxMaxAges
                : null;

        private static bool HasCutoffBeforeTheEarliestTime(OutboxMaxAges? maxAges, DateTimeOffset now) =>
            maxAges is not null && maxAges.ByTopic.Values.Any(maxAge => PutsCutoffBeforeTheEarliestTime(maxAge, now));

        private static bool IsPastMaxAge(Message message, OutboxMaxAges? maxAges, DateTimeOffset now) =>
            maxAges is not null
            && maxAges.ByTopic.TryGetValue(message.Header.Topic, out var maxAge)
            && !PutsCutoffBeforeTheEarliestTime(maxAge, now)
            && message.Header.TimeStamp < now - maxAge;

        private static bool PutsCutoffBeforeTheEarliestTime(TimeSpan maxAge, DateTimeOffset now) =>
            maxAge > now - DateTimeOffset.MinValue;
    }
}

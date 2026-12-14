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
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter
{
    /// <summary>
    /// Used to archive messages from an Outbox
    /// </summary>
    /// <typeparam name="TMessage">The type of message to archive</typeparam>
    /// <typeparam name="TTransaction">The transaction type of the Db</typeparam>
    public partial class OutboxArchiver<TMessage, TTransaction> where TMessage : Message
    {
        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<OutboxArchiver<TMessage, TTransaction>>();
        private readonly IAmARequestContextFactory _requestContextFactory;
        private readonly IAmAnOutboxSync<TMessage, TTransaction>? _outBox;
        private readonly IAmAnOutboxAsync<TMessage, TTransaction>? _asyncOutbox;
        private readonly IAmAnArchiveProvider _archiveProvider;
        private readonly int _archiveBatchSize;
        private readonly IAmABrighterTracer? _tracer;
        private readonly InstrumentationOptions _instrumentationOptions;
        private readonly Dictionary<RoutingKey, OutboxMaxAges> _onlyExpiredAges;
        private readonly OutboxMaxAges _maxAges;
        private readonly RoutingKey[] _expiringTopics;
        private int _nextExpiredStart;
        private readonly OutboxNotificationRegistry? _notifications;
        private readonly TimeProvider _timeProvider;
        private const string TopicArgsKey = "Topic";

        /// <summary>
        /// Used to archive messages from an Outbox
        /// </summary>
        /// <typeparam name="TMessage">The type of message to archive</typeparam>
        /// <typeparam name="TTransaction">The transaction type of the Db</typeparam>
        /// <param name="outbox">The outbox to archive messages from</param>
        /// <param name="archiveProvider">The archive provider that receives the archived messages</param>
        /// <param name="requestContextFactory">Creates the request context of a run; when null, an in-memory factory is used</param>
        /// <param name="archiveBatchSize">The most messages a run moves in each of its passes; defaults to 100</param>
        /// <param name="tracer">The tracer for the archive spans; when null, no spans are created</param>
        /// <param name="instrumentationOptions">How verbose the instrumentation should be; defaults to <see cref="InstrumentationOptions.All"/></param>
        /// <param name="producerRegistry">
        /// The producer registry whose publications give each topic's <see cref="Publication.MaxAge"/>. Optional; when
        /// null, no topic has a max age and a run moves no expired message.
        /// </param>
        /// <param name="notifications">
        /// The registry of the channels to raise <see cref="OutboxNotificationKind.Expired"/> on. Optional; when null,
        /// expired messages are still moved, but nothing is raised.
        /// </param>
        /// <param name="timeProvider">
        /// The clock the archiver checks each message's age against, and that stamps the expired mark and the
        /// notifications; when null, <see cref="TimeProvider.System"/>.
        /// </param>
        public OutboxArchiver(
            IAmAnOutbox outbox,
            IAmAnArchiveProvider archiveProvider,
            IAmARequestContextFactory? requestContextFactory = null,
            int archiveBatchSize = 100,
            IAmABrighterTracer? tracer = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All,
            IAmAProducerRegistry? producerRegistry = null,
            OutboxNotificationRegistry? notifications = null,
            TimeProvider? timeProvider = null)
        {
            var publications = producerRegistry?.Producers.Select(producer => producer.Publication).ToArray() ?? [];
            _maxAges = OutboxMaxAges.From(publications);
            _expiringTopics = _maxAges.ByTopic.Keys.OrderBy(topic => topic.Value, StringComparer.Ordinal).ToArray();
            _onlyExpiredAges = _maxAges.ByTopic.Keys.ToDictionary(
                topic => topic,
                topic => OutboxMaxAges.From(publications.Where(publication => publication.Topic == topic)));
            _notifications = notifications;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _archiveProvider = archiveProvider;
            _archiveBatchSize = archiveBatchSize;
            _tracer = tracer;
            _instrumentationOptions = instrumentationOptions;
            _requestContextFactory = requestContextFactory ?? new InMemoryRequestContextFactory();
            
            if (outbox is IAmAnOutboxSync<TMessage, TTransaction> syncOutbox) _outBox = syncOutbox;
            if (outbox is IAmAnOutboxAsync<TMessage, TTransaction> asyncOutbox) _asyncOutbox = asyncOutbox;
        }

        /// <summary>
        /// Do we have an async outbox defined?
        /// </summary>
        /// <returns>true if defined</returns>
        public bool HasAsyncOutbox() => _asyncOutbox != null;

        /// <summary>
        /// Do we have a synchronous outbox defined?
        /// </summary>
        /// <returns>true if defined</returns>
        public bool HasOutbox() => _outBox != null;

        private const string NoSyncOutboxError = "A sync Outbox must be defined.";
        private const string NoArchiveProviderError = "An Archive Provider must be defined.";
        private const string NoAsyncOutboxError = "An async Outbox must be defined.";

        /// <summary>
        /// Archive Message from the outbox to the outbox archive provider
        /// Outbox Archiver will swallow any errors during the archive process, but record them. Assumption is
        /// that these are transient errors which can be retried
        /// </summary>
        /// <param name="dispatchedSince">How stale is the message that we want archive</param>
        /// <param name="requestContext">The context for the request pipeline; gives us the OTel span for example</param>
        /// <remarks>
        /// After the dispatched messages, a run also moves messages that were never dispatched and are older than the
        /// max age of their topic, up to the batch size. Each is marked with <see cref="Message.ExpiredAtHeaderName"/>
        /// before the archive provider receives it, and <see cref="OutboxNotificationKind.Expired"/> is raised for it
        /// when notifications are on.
        /// <para>
        /// An expired message the archive provider rejects is skipped and stays in the outbox, while a dispatched one
        /// it rejects still stops the dispatched pass. Each pass and each topic runs even when another fails, and the
        /// run ends with the first exception.
        /// </para>
        /// </remarks>
         public void Archive(TimeSpan dispatchedSince, RequestContext? requestContext = null)
        {
            requestContext ??= _requestContextFactory.Create();
            //This is an archive span parent; we expect individual archiving operations for messages to have their own spans
            var parentSpan = requestContext.Span;
            var span = _tracer?.CreateArchiveSpan(requestContext.Span, dispatchedSince, options: _instrumentationOptions);
            requestContext.Span = span;
            
            try
            {
                if (_outBox is null) throw new ArgumentException(NoSyncOutboxError);
                if (_archiveProvider is null) throw new ArgumentException(NoArchiveProviderError);

                ExceptionDispatchInfo? failure = null;
                try
                {
                    ArchiveDispatched(_outBox, dispatchedSince, requestContext);
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }

                try
                {
                    ArchiveExpired(_outBox, requestContext);
                }
                catch (Exception e) when (failure is not null)
                {
                    Log.ErrorArchivingFromOutbox(s_logger, e);
                }

                failure?.Throw();
            }
            catch (Exception e)
            {
                Log.ErrorArchivingFromOutbox(s_logger, e);
                _tracer?.AddExceptionToSpan(span, [e]);
                throw;
            }
            finally
            {
                _tracer?.EndSpan(span);
                requestContext.Span = parentSpan;
            }
        }

        /// <summary>
        /// Archive Message from the outbox to the outbox archive provider
        /// Outbox Archiver will swallow any errors during the archive process, but record them. Assumption is
        /// that these are transient errors which can be retried       
        /// </summary>
        /// <param name="dispatchedSince">How stale is the message that</param>
        /// <param name="requestContext">The context for the request pipeline; gives us the OTel span for example</param>
        /// <param name="cancellationToken">The Cancellation Token</param>
        /// <remarks>
        /// After the dispatched messages, a run also moves messages that were never dispatched and are older than the
        /// max age of their topic, up to the batch size. Each is marked with <see cref="Message.ExpiredAtHeaderName"/>
        /// before the archive provider receives it, and <see cref="OutboxNotificationKind.Expired"/> is raised for it
        /// when notifications are on.
        /// <para>
        /// An expired message the archive provider rejects is skipped and stays in the outbox, while a dispatched one
        /// it rejects still stops the dispatched pass. Each pass and each topic runs even when another fails, and the
        /// run ends with the first exception.
        /// </para>
        /// </remarks>
        public async Task ArchiveAsync(TimeSpan dispatchedSince, RequestContext? requestContext = null, CancellationToken cancellationToken = default)
        {
            requestContext ??= _requestContextFactory.Create();
            //This is an archive span parent; we expect individual archiving operations for messages to have their own spans
            var parentSpan = requestContext.Span;
            var span = _tracer?.CreateArchiveSpan(requestContext.Span, dispatchedSince, options: _instrumentationOptions);
            requestContext.Span = span;
            
            try
            {
                if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);
                if (_archiveProvider is null) throw new ArgumentException(NoArchiveProviderError);

                ExceptionDispatchInfo? failure = null;
                try
                {
                    await ArchiveDispatchedAsync(_asyncOutbox, dispatchedSince, requestContext, cancellationToken);
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }

                try
                {
                    await ArchiveExpiredAsync(_asyncOutbox, requestContext, cancellationToken);
                }
                catch (Exception e) when (failure is not null && !cancellationToken.IsCancellationRequested)
                {
                    Log.ErrorArchivingFromOutbox(s_logger, e);
                }

                failure?.Throw();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                BrighterTracer.RecordCancellation(span);
                throw;
            }
            catch (Exception e)
            {
                Log.ErrorArchivingFromOutbox(s_logger, e);
                _tracer?.AddExceptionToSpan(span, [e]);
                throw;
            }
            finally
            {
                _tracer?.EndSpan(span);
                requestContext.Span = parentSpan;
            }
        }

        private void ArchiveDispatched(
            IAmAnOutboxSync<TMessage, TTransaction> outbox,
            TimeSpan dispatchedSince,
            RequestContext requestContext)
        {
            var messages = outbox
                .DispatchedMessages(dispatchedSince, requestContext, _archiveBatchSize)
                .ToArray();

            Log.FoundMessagesToArchive(s_logger, messages.Length, _archiveBatchSize);

            if (messages.Length <= 0) return;

            foreach (var message in messages)
            {
                _archiveProvider.ArchiveMessage(message);
            }

            outbox.Delete(messages.Select(e => e.Id).ToArray(), requestContext);

            Log.SuccessfullyArchivedMessages(s_logger, messages.Length, _archiveBatchSize);
        }

        private async Task ArchiveDispatchedAsync(
            IAmAnOutboxAsync<TMessage, TTransaction> outbox,
            TimeSpan dispatchedSince,
            RequestContext requestContext,
            CancellationToken cancellationToken)
        {
            var messages = (await outbox.DispatchedMessagesAsync(
                dispatchedSince, requestContext, pageSize: _archiveBatchSize,
                cancellationToken: cancellationToken
            )).ToArray();

            if (messages.Length <= 0)
            {
            }
            else
            {
                foreach (var message in messages)
                {
                    await _archiveProvider.ArchiveMessageAsync(message, cancellationToken);
                }

                await outbox.DeleteAsync(messages.Select(e => e.Id).ToArray(), requestContext,
                    cancellationToken: cancellationToken
                );
            }
        }

        private void ArchiveExpired(
            IAmAnOutboxSync<TMessage, TTransaction> outbox,
            RequestContext requestContext)
        {
            if (_expiringTopics.Length == 0)
                return;

            var start = _nextExpiredStart % _expiringTopics.Length;
            _nextExpiredStart = start + 1;
            var remaining = _archiveBatchSize;
            ExceptionDispatchInfo? failure = null;
            for (var visited = 0; visited < _expiringTopics.Length; visited++)
            {
                if (remaining <= 0)
                    break;
                var topic = _expiringTopics[(start + visited) % _expiringTopics.Length];
                try
                {
                    var (moved, rejection) = ArchiveExpiredOfTopic(outbox, topic, remaining, requestContext);
                    remaining -= moved;
                    failure ??= rejection;
                }
                catch (Exception e)
                {
                    Log.ErrorArchivingExpiredTopic(s_logger, e, topic.Value);
                    failure ??= ExceptionDispatchInfo.Capture(e);
                }
            }

            failure?.Throw();
        }

        private (int Moved, ExceptionDispatchInfo? Rejection) ArchiveExpiredOfTopic(
            IAmAnOutboxSync<TMessage, TTransaction> outbox,
            RoutingKey topic,
            int pageSize,
            RequestContext requestContext)
        {
            var messages = outbox
                .OutstandingMessages(TimeSpan.Zero, requestContext, pageSize: pageSize, pageNumber: 1, args: OnlyExpiredArgs(topic))
                .Where(message => IsExpiredOn(topic, message))
                .ToArray();

            if (messages.Length <= 0)
                return (0, null);

            var accepted = new List<Id>();
            ExceptionDispatchInfo? rejection = null;
            foreach (var message in messages)
            {
                MarkExpired(message);
                try
                {
                    _archiveProvider.ArchiveMessage(message);
                }
                catch (Exception e)
                {
                    Log.ErrorArchivingExpiredMessage(s_logger, e, message.Id.Value, topic.Value);
                    rejection ??= ExceptionDispatchInfo.Capture(e);
                    continue;
                }

                accepted.Add(message.Id);
                _notifications?.RaiseExpired(message, _maxAges.ByTopic[topic], _timeProvider.GetUtcNow());
            }

            if (accepted.Count > 0)
            {
                try
                {
                    outbox.Delete(accepted.ToArray(), requestContext);
                }
                catch (Exception e)
                {
                    //the accepted messages stay in the outbox, but they still count against the batch
                    Log.ErrorArchivingExpiredTopic(s_logger, e, topic.Value);
                    rejection ??= ExceptionDispatchInfo.Capture(e);
                }
            }

            return (accepted.Count, rejection);
        }

        private async Task ArchiveExpiredAsync(
            IAmAnOutboxAsync<TMessage, TTransaction> outbox,
            RequestContext requestContext,
            CancellationToken cancellationToken)
        {
            if (_expiringTopics.Length == 0)
                return;

            var start = _nextExpiredStart % _expiringTopics.Length;
            _nextExpiredStart = start + 1;
            var remaining = _archiveBatchSize;
            ExceptionDispatchInfo? failure = null;
            for (var visited = 0; visited < _expiringTopics.Length; visited++)
            {
                if (remaining <= 0)
                    break;
                var topic = _expiringTopics[(start + visited) % _expiringTopics.Length];
                try
                {
                    var (moved, rejection) = await ArchiveExpiredOfTopicAsync(outbox, topic, remaining, requestContext, cancellationToken);
                    remaining -= moved;
                    failure ??= rejection;
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested)
                {
                    Log.ErrorArchivingExpiredTopic(s_logger, e, topic.Value);
                    failure ??= ExceptionDispatchInfo.Capture(e);
                }
            }

            failure?.Throw();
        }

        private async Task<(int Moved, ExceptionDispatchInfo? Rejection)> ArchiveExpiredOfTopicAsync(
            IAmAnOutboxAsync<TMessage, TTransaction> outbox,
            RoutingKey topic,
            int pageSize,
            RequestContext requestContext,
            CancellationToken cancellationToken)
        {
            var messages = (await outbox.OutstandingMessagesAsync(
                TimeSpan.Zero, requestContext, pageSize: pageSize, pageNumber: 1,
                args: OnlyExpiredArgs(topic), cancellationToken: cancellationToken
            )).Where(message => IsExpiredOn(topic, message)).ToArray();

            if (messages.Length <= 0)
                return (0, null);

            var accepted = new List<Id>();
            ExceptionDispatchInfo? rejection = null;
            foreach (var message in messages)
            {
                MarkExpired(message);
                try
                {
                    await _archiveProvider.ArchiveMessageAsync(message, cancellationToken);
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested)
                {
                    Log.ErrorArchivingExpiredMessage(s_logger, e, message.Id.Value, topic.Value);
                    rejection ??= ExceptionDispatchInfo.Capture(e);
                    continue;
                }

                accepted.Add(message.Id);
                _notifications?.RaiseExpired(message, _maxAges.ByTopic[topic], _timeProvider.GetUtcNow());
            }

            if (accepted.Count > 0)
            {
                try
                {
                    await outbox.DeleteAsync(
                        accepted.ToArray(),
                        requestContext,
                        cancellationToken: cancellationToken
                    );
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested)
                {
                    //the accepted messages stay in the outbox, but they still count against the batch
                    Log.ErrorArchivingExpiredTopic(s_logger, e, topic.Value);
                    rejection ??= ExceptionDispatchInfo.Capture(e);
                }
            }

            return (accepted.Count, rejection);
        }

        private Dictionary<string, object> OnlyExpiredArgs(RoutingKey topic) => new()
        {
            [OutboxMaxAges.OnlyExpiredArgsKey] = _onlyExpiredAges[topic],
            [TopicArgsKey] = topic.Value
        };

        private bool IsExpiredOn(RoutingKey topic, Message message) =>
            message.Header.Topic == topic
            && _timeProvider.GetUtcNow() - message.Header.TimeStamp > _maxAges.ByTopic[topic];

        private void MarkExpired(Message message) =>
            message.Header.Bag[Message.ExpiredAtHeaderName] = _timeProvider.GetUtcNow().ToString("O");

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Information, "Found {NumberOfMessageArchived} message to archive, batch size : {BatchSize}")]
            public static partial void FoundMessagesToArchive(ILogger logger, int numberOfMessageArchived, int batchSize);

            [LoggerMessage(LogLevel.Information, "Successfully archived {NumberOfMessageArchived}, batch size : {BatchSize}")]
            public static partial void SuccessfullyArchivedMessages(ILogger logger, int numberOfMessageArchived, int batchSize);

            [LoggerMessage(LogLevel.Error, "Error while archiving from the outbox")]
            public static partial void ErrorArchivingFromOutbox(ILogger logger, Exception ex);

            [LoggerMessage(LogLevel.Error, "Error while archiving the expired messages of topic {Topic}")]
            public static partial void ErrorArchivingExpiredTopic(ILogger logger, Exception ex, string topic);

            [LoggerMessage(LogLevel.Error, "Error while archiving expired message {MessageId} of topic {Topic}; it stays in the outbox")]
            public static partial void ErrorArchivingExpiredMessage(ILogger logger, Exception ex, string messageId, string topic);
        }
    }
}


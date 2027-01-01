#region Licence
/* The MIT License (MIT)
Copyright © 2022 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Scheduler.Events;
using Polly;
using Polly.Registry;

// ReSharper disable StaticMemberInGenericType

namespace Paramore.Brighter
{
    /// <summary>
    /// Mediates the interaction between a producer and an outbox. As we want to write to the outbox, and then send from there
    /// to the producer, we need to take control of produce operations to mediate between the two in a transaction.
    /// NOTE: This class is singleton. The CommandProcessor by contrast, is transient or more typically scoped. 
    /// </summary>
    public partial class OutboxProducerMediator<TMessage, TTransaction> : IAmAnOutboxProducerMediator,
        IAmAnOutboxProducerMediator<TMessage, TTransaction>
        where TMessage : Message
    {
        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<CommandProcessor>();

        private readonly ResiliencePipelineRegistry<string> _resiliencePipelineRegistry;
        private readonly IAmAMessageMapperRegistry _messageMapperRegistry;
        private readonly IAmAMessageTransformerFactory _messageTransformerFactory;
        private readonly IAmAMessageTransformerFactoryAsync _messageTransformerFactoryAsync;
        private readonly bool _ownsRegistry;
        private readonly bool _ownsTransformerFactories;
        private readonly TransformPipelineBuilder _transformPipelineBuilder;
        private readonly TransformPipelineBuilderAsync _transformPipelineBuilderAsync;
        private readonly IAmAnOutboxSync<TMessage, TTransaction>? _outBox;
        private readonly IAmAnOutboxAsync<TMessage, TTransaction>? _asyncOutbox;
        private readonly int _outboxTimeout;
        private readonly IAmAProducerRegistry _producerRegistry;
        private readonly InstrumentationOptions _instrumentationOptions;
        private readonly IAmAPublicationFinder _publicationFinder;
        private readonly IAmAnOutboxCircuitBreaker? _outboxCircuitBreaker;
        private readonly ConcurrentDictionary<string, List<TMessage>> _outboxBatches = new();

        private readonly SemaphoreSlim _backgroundClearSemaphore = new(1, 1);

        private DateTimeOffset _lastOutStandingMessageCheckAt;

        private const string NoSyncOutboxError = "A sync Outbox must be defined.";
        private const string NoAsyncOutboxError = "An async Outbox must be defined.";
            
        private int _outStandingCount;
        // The default ceiling of IAmAnOutboxSync/Async.GetOutstandingMessageCount
        private const int DefaultOutstandingCountCeiling = 100;
        //an int rather than a bool so Dispose can claim it with a single atomic Interlocked.Exchange:
        //an owner and the container disposing concurrently must run CloseAll() (broker I/O) and the factory
        //disposals exactly once
        private int _disposed;
        //1 while a check of the outstanding count is queued or running: an int rather than a bool so one caller can
        //claim it with a single atomic Interlocked.CompareExchange
        private int _outstandingCheckInFlight;
        private readonly int _maxOutStandingMessages;
        private readonly TimeSpan _maxOutStandingCheckInterval;
        private readonly Dictionary<string, object> _outBoxBag;
        private readonly IAmABrighterTracer? _tracer;
        private readonly TimeProvider _timeProvider;
        private readonly IAmABrighterOutboxMeter? _outboxMeter;
        private readonly OutboxNotificationRegistry? _notifications;
        private readonly OutboxMaxAges _maxAges;

        // One entry per send still awaiting its confirmation. The same id can be in flight more than once (two
        // explicit clears of one message), and a confirmation carries only the id, so each id keeps a queue.
        private readonly Dictionary<string, Queue<(OutboxClearSource ClearSource, DateTimeOffset? CreatedAt)>> _pendingConfirmations =
            new(StringComparer.Ordinal);

        // Ids of Calls sent via CallViaExternalBus that are still awaiting their confirmation. A Call
        // never deposits an outbox row, so its confirmation must not mark the message dispatched.
        private readonly HashSet<string> _callConfirmations = new(StringComparer.Ordinal);
        private readonly object _callConfirmationsLock = new();

        /// <inheritdoc />
        public IAmAnOutbox? Outbox => (IAmAnOutbox?)_outBox ?? _asyncOutbox;
        
        /// <summary>
        /// Creates an instance of the Outbox Producer Mediator
        /// </summary>
        /// <param name="producerRegistry">A registry of producers</param>
        /// <param name="resiliencePipelineRegistry">A registry for reliability policies</param>
        /// <param name="mapperRegistry">The mapper registry; it should also implement IAmAMessageMapperRegistryAsync</param>
        /// <param name="messageTransformerFactory">The factory used to create a transformer pipeline for a message mapper</param>
        /// <param name="messageTransformerFactoryAsync">The factory used to create a transformer pipeline for an async message mapper</param>
        /// <param name="tracer"></param>
        /// <param name="publicationFinder">A publication finder.</param>
        /// <param name="outboxCircuitBreaker">Track unhealthy topics and allow for cooldown, should be registered as singleton and shared with Outbox</param>
        /// <param name="outbox">An outbox for transactional messaging, if none is provided, use an InMemoryOutbox</param>
        /// <param name="requestContextFactory"></param>
        /// <param name="outboxTimeout">How long to timeout for with an outbox</param>
        /// <param name="maxOutStandingMessages">How many messages can become outstanding in the Outbox before we throw an OutboxLimitReached exception</param>
        /// <param name="maxOutStandingCheckInterval">
        /// The minimum time between background checks for maxOutStandingMessages, measured from when the previous check
        /// was queued. The mediator keeps at most one check in flight, so with <see cref="TimeSpan.Zero"/> a clear queues
        /// a check only if the previous one has finished. It is also the minimum age a message must have in the outbox
        /// to count as outstanding. Ignored when maxOutStandingMessages is -1 (no limit), as the outbox is then not
        /// consulted for the count. Defaults to one second when null.
        /// </param>
        /// <param name="outBoxBag">An outbox may require additional arguments, such as a topic list to search</param>
        /// <param name="timeProvider"></param>
        /// <param name="instrumentationOptions">How verbose do we want our instrumentation to be</param>
        /// <param name="ownsRegistry">
        /// Does this mediator own the message mapper registry, so that <see cref="Dispose()"/> should dispose it?
        /// Defaults to <c>false</c> for the manual-wiring path, where the registry is routinely shared with a
        /// Dispatcher or another bus and must not be torn down from under it. The DI path
        /// (<c>BuildOutBoxProducerMediator</c>) news up a registry solely for this mediator and passes <c>true</c>.
        /// </param>
        /// <param name="ownsTransformerFactories">
        /// Does this mediator own the transform factories, so that <see cref="Dispose()"/> should dispose them?
        /// Defaults to <c>false</c> for the manual-wiring path; the DI path passes <c>true</c>.
        /// </param>
        /// <param name="outboxMeter">
        /// Records Outbox metrics. Optional; when null, no Outbox metrics are recorded. Registered by
        /// <c>AddBrighterInstrumentation()</c> when Brighter metrics are configured.
        /// </param>
        /// <param name="notifications">
        /// The registry of the channels the mediator raises outbox notifications on, one for each publication. Optional; when null, no notifications are raised.
        /// The registry must be built from the producers of <paramref name="producerRegistry"/>, and serves only one
        /// mediator: otherwise the constructor throws a <see cref="ConfigurationException"/>.
        /// </param>
        public OutboxProducerMediator(
            IAmAProducerRegistry producerRegistry,
            ResiliencePipelineRegistry<string> resiliencePipelineRegistry,
            IAmAMessageMapperRegistry mapperRegistry,
            IAmAMessageTransformerFactory messageTransformerFactory,
            IAmAMessageTransformerFactoryAsync messageTransformerFactoryAsync,
            IAmABrighterTracer? tracer,
            IAmAPublicationFinder publicationFinder,
            IAmAnOutbox? outbox = null,
            IAmAnOutboxCircuitBreaker? outboxCircuitBreaker = null,
            IAmARequestContextFactory? requestContextFactory = null,
            int outboxTimeout = 300,
            int maxOutStandingMessages = -1,
            TimeSpan? maxOutStandingCheckInterval = null,
            Dictionary<string, object>? outBoxBag = null,
            TimeProvider? timeProvider = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All,
            bool ownsRegistry = false,
            bool ownsTransformerFactories = false,
            IAmABrighterOutboxMeter? outboxMeter = null,
            OutboxNotificationRegistry? notifications = null)
        {
            _producerRegistry = producerRegistry ??
                                throw new ConfigurationException("Missing Producer Registry for External Bus Services");
            _resiliencePipelineRegistry = resiliencePipelineRegistry ??
                              throw new ConfigurationException("Missing Resilience Pipeline Registry for External Bus Services");

            requestContextFactory ??= new InMemoryRequestContextFactory();

            if (mapperRegistry is null)
                throw new ConfigurationException(
                    "A Command Processor with an external bus must have a message mapper registry that implements IAmAMessageMapperRegistry");
            if (mapperRegistry is not IAmAMessageMapperRegistryAsync mapperRegistryAsync)
                throw new ConfigurationException(
                    "A Command Processor with an external bus must have a message mapper registry that implements IAmAMessageMapperRegistryAsync");
            if (messageTransformerFactory is null || messageTransformerFactoryAsync is null)
                throw new ConfigurationException(
                    "A Command Processor with an external bus must have a message transformer factory");
            
            _timeProvider = timeProvider ?? TimeProvider.System;
            _lastOutStandingMessageCheckAt = _timeProvider.GetUtcNow();
            _outboxMeter = outboxMeter;
            _notifications = notifications;

            _messageMapperRegistry = mapperRegistry;
            _messageTransformerFactory = messageTransformerFactory;
            _messageTransformerFactoryAsync = messageTransformerFactoryAsync;
            _ownsRegistry = ownsRegistry;
            _ownsTransformerFactories = ownsTransformerFactories;

            _transformPipelineBuilder = new TransformPipelineBuilder(mapperRegistry, messageTransformerFactory, instrumentationOptions);
            _transformPipelineBuilderAsync =
                new TransformPipelineBuilderAsync(mapperRegistryAsync, messageTransformerFactoryAsync, instrumentationOptions);

            //default to in-memory; expectation for an in memory box is Message and CommittableTransaction
            outbox ??= new InMemoryOutbox(TimeProvider.System);
            outbox.Tracer = tracer;

            if (outbox is IAmAnOutboxSync<TMessage, TTransaction> syncOutbox) _outBox = syncOutbox;
            if (outbox is IAmAnOutboxAsync<TMessage, TTransaction> asyncOutbox) _asyncOutbox = asyncOutbox;
            _outboxCircuitBreaker = outboxCircuitBreaker;

            _outboxTimeout = outboxTimeout;
            _maxOutStandingMessages = maxOutStandingMessages;
            _maxOutStandingCheckInterval = maxOutStandingCheckInterval ?? TimeSpan.FromMilliseconds(1000);
            _outBoxBag = outBoxBag ?? new Dictionary<string, object>();
            _instrumentationOptions = instrumentationOptions;
            _tracer = tracer;
            _publicationFinder = publicationFinder;
            _maxAges = OutboxMaxAges.From(_producerRegistry.Producers.Select(producer => producer.Publication));

            _notifications?.Attach(_producerRegistry, _timeProvider);
            ConfigureCallbacks(requestContextFactory.Create());
        }

        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            //claim disposed up front with a single atomic exchange: each step below is a teardown backstop
            //that must run at most once. Interlocked closes the window two concurrent Dispose() callers (an
            //owner and the container) would otherwise share — both reading false and both re-running CloseAll()
            //broker I/O plus the factory disposals. A throw from any step must not leave the flag unclaimed.
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            if (disposing)
            {
                //guard every step independently: a failure in one must not skip the rest. Otherwise a throw
                //from CloseAll() would leak the per-resolution IServiceScope each factory retains for a
                //mapper or transform obtained but not released — the exact retention this owner exists to drain.
                try { _producerRegistry.CloseAll(); }
                catch (Exception e) { Log.FailedToCloseProducers(s_logger, e); }
                finally { _notifications?.Close(); }

                //dispose only what this mediator owns. On the DI path it is the sole owner of the runtime
                //mapper/transform factories (built for it in ServiceCollectionExtensions and never registered in
                //the container), so it is constructed owning them: disposing the registry cascades to the two
                //mapper factories it holds; the two transform factories are disposed directly. Without this the
                //per-resolution IServiceScope each factory retains for a mapper or transform obtained but not
                //released is held until the process exits, not at container teardown. On the manual-wiring path
                //the registry is routinely shared with a Dispatcher or another bus, so the mediator is
                //constructed not owning it and leaves it intact for the other owner.
                if (_ownsRegistry)
                    DisposeQuietly(_messageMapperRegistry);

                if (_ownsTransformerFactories)
                {
                    DisposeQuietly(_messageTransformerFactory);
                    DisposeQuietly(_messageTransformerFactoryAsync);
                }
            }
        }

        //Disposes a member if it is IDisposable, swallowing and logging any failure so one factory's fault
        //cannot skip the remaining disposals in the teardown chain.
        private static void DisposeQuietly(object? member)
        {
            try { (member as IDisposable)?.Dispose(); }
            catch (Exception e) { Log.FailedToDisposeOwnedResource(s_logger, member?.GetType().Name ?? "null", e); }
        }

        /// <summary>
        /// Adds a message to the outbox
        /// </summary>
        /// <param name="message">The message to store in the outbox</param>
        /// <param name="requestContext">The context of the request pipeline</param>
        /// <param name="overridingTransactionProvider">The provider of the transaction for the outbox</param>
        /// <param name="continueOnCapturedContext">Use the same thread for a callback</param>
        /// <param name="cancellationToken">Allow cancellation of the message</param>
        /// <param name="batchId">The id of the deposit batch, if this isn't set items will be added to the outbox as they come in and not as a batch</param>
        /// <typeparam name="TTransaction">The type of the transaction used to add to the Outbox</typeparam>
        /// <exception cref="ChannelFailureException">Thrown if we cannot write to the Outbox</exception>
        public async Task AddToOutboxAsync(
            TMessage message,
            RequestContext requestContext,
            IAmABoxTransactionProvider<TTransaction>? overridingTransactionProvider = null,
            bool continueOnCapturedContext = true,
            CancellationToken cancellationToken = default,
            string? batchId = null)
        {
            if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);
            
            if (batchId != null)
            {
                GetBatchOrThrow(batchId).Add(message);
                return;
            }

            CheckOutboxOutstandingLimit();

            BrighterTracer.WriteOutboxEvent(BoxDbOperation.Add, message, requestContext.Span,
                overridingTransactionProvider != null, true, _instrumentationOptions);

            var written = await ExecuteWithResiliencePipelineAsync(
                async ct =>
                {
                    await _asyncOutbox
                        .AddAsync(message, requestContext, _outboxTimeout, overridingTransactionProvider, ct)
                        .ConfigureAwait(continueOnCapturedContext);
                },
                requestContext,
                continueOnCapturedContext,
                cancellationToken
            ).ConfigureAwait(continueOnCapturedContext);

            if (!written.Succeeded)
                throw written.WriteFailure($"Could not write request {message.Id} to the outbox");

            RecordAdded(message);
        }

        /// <summary>
        /// Adds a message to the outbox
        /// </summary>
        /// <param name="message">The message we intend to send</param>
        /// <param name="overridingTransactionProvider">A transaction provider that gives us the transaction to use with the Outbox</param>
        /// <param name="requestContext">The context of the request pipeline</param>
        /// <param name="batchId">The id of the deposit batch, if this isn't set items will be added to the outbox as they come in and not as a batch</param>
        /// <exception cref="ChannelFailureException">Thrown if we fail to write all the messages</exception>
        public void AddToOutbox(
            TMessage message,
            RequestContext requestContext,
            IAmABoxTransactionProvider<TTransaction>? overridingTransactionProvider = null,
            string? batchId = null
        )
        {
            if (_outBox is null) throw new ArgumentException(NoSyncOutboxError);
            if (batchId != null)
            {
                GetBatchOrThrow(batchId).Add(message);
                return;
            }

            CheckOutboxOutstandingLimit();

            BrighterTracer.WriteOutboxEvent(BoxDbOperation.Add, message, requestContext.Span,
                overridingTransactionProvider != null, false, _instrumentationOptions);

            var written = ExecuteWithResiliencePipeline(() =>
                {
                    _outBox.Add(message, requestContext, _outboxTimeout, overridingTransactionProvider);
                },
                requestContext
            );

            if (!written)
                throw new ChannelFailureException($"Could not write message {message.Id} to the outbox");

            RecordAdded(message);
        }

        /// <summary>
        /// Used with RPC to call a remote service via the external bus
        /// </summary>
        /// <param name="outMessage">The message to send</param>
        /// <param name="requestContext">The context of the request pipeline</param>        
        /// <typeparam name="T">The type of the call</typeparam>
        /// <typeparam name="TResponse">The type of the response</typeparam>
        public void CallViaExternalBus<T, TResponse>(Message outMessage, RequestContext? requestContext)
            where T : class, ICall where TResponse : class, IResponse
        {
            //We assume that this only occurs over a blocking producer
            var producer = _producerRegistry.LookupSyncBy(outMessage.Header.Topic);
            // register before sending: the confirmation can arrive before Send returns. The recorded id
            // tells the confirmation handler this send never had an outbox row to mark dispatched.
            var confirming = producer is ISupportPublishConfirmation;
            if (confirming) TrackCallConfirmation(outMessage.Id);
            try
            {
                ExecuteWithResiliencePipeline(
                    () => producer.Send(outMessage),
                    requestContext
                );
            }
            catch
            {
                if (confirming) UntrackCallConfirmation(outMessage.Id);
                throw;
            }
        }

        /// <summary>
        /// This is the clear outbox for explicit clearing of messages.
        /// </summary>
        /// <param name="posts">The ids of the posts that you would like to clear</param>
        /// <param name="requestContext">The request context for the pipeline</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <exception cref="InvalidOperationException">Thrown if there is no outbox defined</exception>
        /// <remarks>
        /// If any of the requested message ids are not found in the outbox (for example because compaction has
        /// already removed them), the missing ids are logged at Error level and the remaining messages are
        /// dispatched. No exception is thrown for missing messages.
        /// </remarks>
        public void ClearOutbox(
            Id[] posts,
            RequestContext requestContext,
            Dictionary<string, object>? args = null)
        {
            if (!HasOutbox())
                throw new InvalidOperationException("No outbox defined.");

            // Only allow a single Clear to happen at a time
            var parentSpan = requestContext.Span;

            var childSpans = new ConcurrentDictionary<string, Activity>();
            try
            {
                // Get all the messages being cleared in a batch to keep db operations down
                var messages = _outBox!.Get(posts, requestContext).ToArray();
                if (messages.Length != posts.Length)
                {
                    var missingMessageIds = posts.Where(id => !messages.Any(m => m.Id == id));
                    Log.OutboxMessagesNotFound(s_logger, string.Join(",", missingMessageIds));
                }
                BrighterTracer.WriteOutboxEvent(BoxDbOperation.Get, messages, parentSpan, false, false,
                        _instrumentationOptions);

                foreach (var message in messages)
                {
                    var span = _tracer?.CreateClearSpan(CommandProcessorSpanOperation.Clear, requestContext.Span,
                        message.Id, _instrumentationOptions);
                    if (span is not null)
                    {
                        childSpans.TryAdd(message.Id.Value, span);
                        requestContext.Span = span;
                    }

                    try
                    {
                        Dispatch([message], requestContext, OutboxClearSource.Explicit, args);
                    }
                    finally
                    {
                        _tracer?.EndSpan(span);
                    }
                }
            }
            finally
            {
                requestContext.Span = parentSpan;
            }

            CheckOutstandingMessages(requestContext);
        }

        /// <summary>
        /// This is the clear outbox for explicit clearing of messages.
        /// </summary>
        /// <param name="posts">The ids of the posts that you would like to clear</param>
        /// <param name="continueOnCapturedContext">Should we use the same thread in the callback</param>
        /// <param name="requestContext">The request context for the pipeline</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <param name="cancellationToken">Allow cancellation of the operation</param>
        /// <exception cref="InvalidOperationException">Thrown if there is no async outbox defined</exception>
        /// <remarks>
        /// If any of the requested message ids are not found in the outbox (for example because compaction has
        /// already removed them), the missing ids are logged at Error level and the remaining messages are
        /// dispatched. No exception is thrown for missing messages.
        /// </remarks>
        public async Task ClearOutboxAsync(
            IEnumerable<Id> posts,
            RequestContext requestContext,
            bool continueOnCapturedContext = true,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default
        )
        {
            if (!HasAsyncOutbox())
                throw new InvalidOperationException("No async outbox defined.");

            var parentSpan = requestContext.Span;

            var batchSpan = parentSpan?.GetCustomProperty(BrighterTracer.ActiveClearBatchProperty) is true ? parentSpan : null;
            IAmATripBatch? trips = null;
            try
            {
                trips = BeginTripBatchOrNull();
                // Get all the messages being cleared in a batch to keep db operations down
                var postArray = posts as Id[] ?? posts.ToArray();
                Message[] messages = (await _asyncOutbox!.GetAsync(postArray, requestContext)).ToArray();
                if (messages.Length != postArray.Length)
                {
                    var missingMessageIds = postArray.Where(id => !messages.Any(m => m.Id == id));
                    Log.OutboxMessagesNotFound(s_logger, string.Join(",", missingMessageIds));
                }
                BrighterTracer.WriteOutboxEvent(BoxDbOperation.Get, messages, parentSpan, false, true,
                        _instrumentationOptions);

                foreach (var message in messages)
                {
                    var span = _tracer?.CreateClearSpan(CommandProcessorSpanOperation.Clear, parentSpan,
                        message.Id, _instrumentationOptions);
                    if (span != null)
                        requestContext.Span = span;

                    try
                    {
                        await DispatchAsync([message], requestContext, OutboxClearSource.Explicit, continueOnCapturedContext,
                            cancellationToken, new DispatchSpans(span, batchSpan), trips);
                    }
                    finally
                    {
                        _tracer?.EndSpan(span);
                    }
                }
            }
            finally
            {
                try
                {
                    await WriteTripsOrWarnAsync(trips);
                }
                finally
                {
                    requestContext.Span = parentSpan;
                }
            }

            CheckOutstandingMessages(requestContext);
        }

        /// <summary>
        /// This is the clear outbox for explicit clearing of messages. It runs a task in the background to clear the outbox.
        /// This method returns whilst that thread runs, so it is non-blocking but also does not indicate the clear has
        /// happened by returning control - that happens in parallel. 
        /// </summary>
        /// <remarks>Only works for Async Outboxes</remarks>
        /// <param name="amountToClear">Maximum number to clear.</param>
        /// <param name="minimumAge">The minimum age of messages to be cleared.</param>
        /// <param name="useBulk">Use bulk sending capability of the message producer, this must be paired with useAsync.</param>
        /// <param name="requestContext">The request context for the pipeline</param>
        /// <param name="args">Optional bag of arguments required by an outbox implementation to sweep</param>
        /// <param name="cancellationToken">Cancellation Token</param>
        public async Task ClearOutstandingFromOutboxAsync(int amountToClear,
            TimeSpan minimumAge,
            bool useBulk,
            RequestContext requestContext,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            if (HasAsyncOutbox())
                await BackgroundDispatchUsingAsync(amountToClear, minimumAge, useBulk, requestContext, args, cancellationToken);
            else
                throw new InvalidOperationException("No Async outbox defined.");
        }

        /// <summary>
        /// Given a request, run the transformation pipeline to create a message
        /// </summary>
        /// <param name="request">The request</param>
        /// <param name="requestContext">The context of the request pipeline</param>
        /// <typeparam name="TRequest">the type of the request</typeparam>
        /// <returns></returns>
        public Message CreateMessageFromRequest<TRequest>(TRequest request, RequestContext requestContext)
            where TRequest : class, IRequest
        {
            // The fired scheduler message is a special case
            // Because the message is in the raw form already, just waiting to be fired
            if (request is FireSchedulerMessage scheduler)
            {
                return scheduler.Message;
            }
            
            var message = MapMessage(request, requestContext);
            return message;
        }

        /// <summary>
        /// Given a request, run the transformation pipeline to create a message 
        /// </summary>
        /// <param name="request">The request</param>
        /// <param name="requestContext">The context of the request pipeline</param>
        /// <param name="cancellationToken">Cancel the in-flight operation</param>
        /// <typeparam name="TRequest">The type of the request</typeparam>
        /// <returns></returns>
        public async Task<Message> CreateMessageFromRequestAsync<TRequest>(
            TRequest request,
            RequestContext requestContext,
            CancellationToken cancellationToken
        ) where TRequest : class, IRequest
        {
            // The fired scheduler message is a special case
            // Because the message is in the raw form already, just waiting to be fired
            if (request is FireSchedulerMessage schedulerMessage)
            {
                return schedulerMessage.Message;
            }
            
            var message = await MapMessageAsync(request, requestContext, cancellationToken);
            return message;
        }

        /// <summary>
        /// Intended for usage with the CommandProcessor's Call method, this method will create a request from a message
        /// Sync over async as we block on Call
        /// </summary>
        /// <param name="message">The message that forms a reply to a call</param>
        /// <param name="request">The request constructed from that message</param>
        /// <param name="requestContext">The context of the request pipeline</param>
        /// <typeparam name="TRequest">The type of the request</typeparam>
        /// <exception cref="ArgumentOutOfRangeException">Thrown if there is no message mapper for the request</exception>
        public void CreateRequestFromMessage<TRequest>(Message message, RequestContext? requestContext,
            out TRequest request)
            where TRequest : class, IRequest
        {
            if (_transformPipelineBuilderAsync.HasPipeline<TRequest>())
            {
                var pipeline = _transformPipelineBuilderAsync.BuildUnwrapPipeline<TRequest>();
                try
                {
                    request = pipeline
                        .UnwrapAsync(message, requestContext)
                        .GetAwaiter()
                        .GetResult();
                }
                finally
                {
                    //Release after the request is built. A throwing mapper/transform release must not abort
                    //a reply whose request has already been unwrapped, so it is logged, not surfaced. This is
                    //the sync-over-async Call path, so release synchronously through IDisposable.
                    ReleasePipeline(pipeline, message.Id);
                }
            }
            else if (_transformPipelineBuilder.HasPipeline<TRequest>())
            {
                var pipeline = _transformPipelineBuilder.BuildUnwrapPipeline<TRequest>();
                try
                {
                    request = pipeline.Unwrap(message, requestContext);
                }
                finally
                {
                    ReleasePipeline(pipeline, message.Id);
                }
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(request), "No message mapper defined for request");
            }
        }

        /// <summary>
        /// Commence a batch of outbox messages to add
        /// </summary>
        /// <returns>The ID of the new batch</returns>
        public string StartBatchAddToOutbox()
        {
            var batchId = Uuid.NewAsString();
            while (!_outboxBatches.TryAdd(batchId, new List<TMessage>()))
            {
                batchId = Uuid.NewAsString();
            }

            return batchId;
        }

        /// <summary>
        /// Flush the batch of Messages to the outbox.
        /// </summary>
        /// <param name="batchId">The ID of the batch to be flushed</param>
        /// <param name="transactionProvider"></param>
        /// <param name="requestContext">The context of the request; if null we will start one via a <see cref="IAmARequestContextFactory"/> </param>
        public void EndBatchAddToOutbox(string batchId, IAmABoxTransactionProvider<TTransaction>? transactionProvider,
            RequestContext requestContext)
        {
            var batch = BeginBatchAddToOutbox(batchId, transactionProvider, requestContext, isAsync: false);

            if (_outBox is null) throw new ArgumentException(NoSyncOutboxError);
            
            var written = ExecuteWithResiliencePipeline(() =>
                {
                    _outBox.Add(batch, requestContext, _outboxTimeout, transactionProvider);
                },
                requestContext
            );

            if (!written)
                throw new ChannelFailureException($"Could not write batch {batchId} to the outbox");

            foreach (var message in batch)
                RecordAdded(message);

            _outboxBatches.TryRemove(batchId, out _);
        }

        /// <summary>
        /// Flush the batch of Messages to the outbox.
        /// </summary>
        /// <param name="batchId">The ID of the batch to be flushed</param>
        /// <param name="transactionProvider"></param>
        /// <param name="requestContext">The context of the request; if null we will start one via a <see cref="IAmARequestContextFactory"/> </param>
        /// <param name="cancellationToken"></param>
        public async Task EndBatchAddToOutboxAsync(string batchId,
            IAmABoxTransactionProvider<TTransaction>? transactionProvider, RequestContext requestContext,
            CancellationToken cancellationToken)
        {
            var batch = BeginBatchAddToOutbox(batchId, transactionProvider, requestContext, isAsync: true);

            if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);

            var written = await ExecuteWithResiliencePipelineAsync(
                async ct =>
                {
                    await _asyncOutbox.AddAsync(batch, requestContext, _outboxTimeout,
                        transactionProvider, ct);
                },
                requestContext,
                cancellationToken: cancellationToken
            );

            if (!written.Succeeded)
                throw written.WriteFailure($"Could not write batch {batchId} to the outbox");

            foreach (var message in batch)
                RecordAdded(message);

            _outboxBatches.TryRemove(batchId, out _);
        }

        /// <summary>
        /// Do we have an async outbox defined?
        /// </summary>
        /// <returns>true if defined</returns>
        public bool HasAsyncOutbox()
        {
            return _asyncOutbox != null;
        }

        /// <summary>
        /// Do we have a synchronous outbox defined?
        /// </summary>
        /// <returns>true if defined</returns>
        public bool HasOutbox()
        {
            return _outBox != null;
        }

        private List<TMessage> BeginBatchAddToOutbox(string batchId,
            IAmABoxTransactionProvider<TTransaction>? transactionProvider,
            RequestContext requestContext,
            bool isAsync)
        {
            CheckOutboxOutstandingLimit();
            
            var batch = GetBatchOrThrow(batchId);
            
            BrighterTracer.WriteOutboxEvent(BoxDbOperation.Add, batch, requestContext.Span,
                transactionProvider != null, isAsync, _instrumentationOptions);
            
            return batch;
        }
        
        private List<TMessage> GetBatchOrThrow(string batchId)
        {
            if (_outboxBatches.TryGetValue(batchId, out var batch)) return batch;

            throw new ArgumentException($"Batch id {batchId} is not active", nameof(batchId));
        }
        
        private async Task BackgroundDispatchUsingAsync(
            int amountToClear,
            TimeSpan timeSinceSent,
            bool useBulk,
            RequestContext requestContext,
            Dictionary<string, object>? args,
            CancellationToken cancellationToken
        )
        {
            _outboxCircuitBreaker?.CoolDown();

            if (await _backgroundClearSemaphore.WaitAsync(TimeSpan.Zero, cancellationToken))
            {
                var parentSpan = requestContext.Span;
                var span = _tracer?.CreateClearSpan(CommandProcessorSpanOperation.Clear, requestContext.Span, null,
                    _instrumentationOptions);
                IAmATripBatch? trips = null;
                try
                {
                    if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);
                    trips = BeginTripBatchOrNull();
                    var sweepArgs = ExcludingExpired(args);
                    Id? previousFirstId = null;
                    for (var page = 1; ; page++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        requestContext.Span = span;
                        var messages = (await _asyncOutbox.OutstandingMessagesAsync(timeSinceSent, requestContext,
                            pageSize: amountToClear, pageNumber: page, trippedTopics: await ReadTrippedTopicsAsync(cancellationToken),
                            args: sweepArgs, cancellationToken: cancellationToken)).ToArray();
                        requestContext.Span = parentSpan;

                        BrighterTracer.WriteOutboxEvent(BoxDbOperation.OutStandingMessages, messages, span, false, true,
                            _instrumentationOptions);
                        Log.FoundMessagesToClear(s_logger, messages.Length, amountToClear);
                        if (messages.Length == 0 || messages[0].Id == previousFirstId)
                            break;

                        var failures = useBulk
                            ? await BulkDispatchAsync(messages, requestContext, OutboxClearSource.Sweeper, true, cancellationToken, new DispatchSpans(span), trips)
                            : await DispatchAsync(messages, requestContext, OutboxClearSource.Sweeper, true, cancellationToken, new DispatchSpans(span), trips);

                        // Only advance past a full page that remained outstanding in its entirety.
                        if (failures != amountToClear || messages.Length != amountToClear)
                            break;
                        previousFirstId = messages[0].Id;
                    }

                    Log.MessagesHaveBeenCleared(s_logger);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    BrighterTracer.RecordCancellation(span);
                    throw;
                }
                catch (Exception e)
                {
                    Log.ErrorWhileDispatchingFromOutbox(s_logger, e);
                    span?.SetStatus(ActivityStatusCode.Error, "Error while dispatching from outbox");
                    throw;
                }
                finally
                {
                    try
                    {
                        await WriteTripsOrWarnAsync(trips);
                    }
                    finally
                    {
                        _tracer?.EndSpan(span);
                        _backgroundClearSemaphore.Release();
                    }
                }

                CheckOutstandingMessages(requestContext);
            }
            else
            {
                requestContext.Span?.SetStatus(ActivityStatusCode.Error);
                Log.SkippingDispatchOfMessages(s_logger);
            }
        }

        private IAmATripBatch? BeginTripBatchOrNull()
        {
            try
            {
                return (_outboxCircuitBreaker as IAmAnOutboxCircuitBreakerAsync)?.BeginTripBatch();
            }
            catch (Exception e)
            {
                Log.FailedToBeginTripBatch(s_logger, e);
                return null;
            }
        }

        private static async Task WriteTripsOrWarnAsync(IAmATripBatch? trips)
        {
            if (trips is null) return;

            try
            {
                await trips.WriteAsync();
            }
            catch (Exception e)
            {
                Log.FailedToWriteTripBatch(s_logger, e);
            }
        }

        private async Task<IEnumerable<RoutingKey>?> ReadTrippedTopicsAsync(CancellationToken cancellationToken)
        {
            if (_outboxCircuitBreaker is IAmAnOutboxCircuitBreakerAsync asyncBreaker)
                return await asyncBreaker.ReadTrippedTopicsAsync(cancellationToken);

            return _outboxCircuitBreaker?.TrippedTopics;
        }

        private Dictionary<string, object>? ExcludingExpired(Dictionary<string, object>? args)
        {
            if (_maxAges.IsEmpty)
                return args;

            var withMaxAges = args is null ? new Dictionary<string, object>() : new Dictionary<string, object>(args);
            withMaxAges[OutboxMaxAges.ExcludeExpiredArgsKey] = _maxAges;
            return withMaxAges;
        }

        private void CheckOutboxOutstandingLimit()
        {
            bool hasOutBox = (_outBox != null || _asyncOutbox != null);
            if (!hasOutBox)
                return;

            Log.OutboxOutstandingMessageCount(s_logger, _outStandingCount);
            // Because a thread recalculates this, we may always be in a delay, so we check on entry for the next outstanding item
            bool exceedsOutstandingMessageLimit =
                _maxOutStandingMessages != -1 && _outStandingCount > _maxOutStandingMessages;

            if (exceedsOutstandingMessageLimit)
                throw new OutboxLimitReachedException(
                    $"The outbox limit of {_maxOutStandingMessages} has been exceeded");
        }

        private void CheckOutstandingMessages(RequestContext? requestContext)
        {
            //With no limit (-1) the count is never compared with a limit, so do not queue a task and query the outbox
            //just to throw the number away
            if (_maxOutStandingMessages == -1)
                return;

            var now = _timeProvider.GetUtcNow();

            var timeSinceLastCheck = now - _lastOutStandingMessageCheckAt;

            Log.TimeSinceLastCheck(s_logger, timeSinceLastCheck.TotalSeconds);

            if (timeSinceLastCheck < _maxOutStandingCheckInterval)
            {
                Log.CheckNotReadyToRunYet(s_logger);
                return;
            }                                                    

            //Keep at most one check in flight: only the caller that claims it records the time and queues the check
            if (Interlocked.CompareExchange(ref _outstandingCheckInFlight, 1, 0) != 0)
                return;

            //Another caller can have queued and finished a whole check between our read of the time of the last check
            //and our claim. Read it again now that we hold the claim (only the holder writes it): if the check is no
            //longer due, give the claim back, so we neither queue a second check within the interval nor move the
            //time of the last check backwards
            if (now - _lastOutStandingMessageCheckAt < _maxOutStandingCheckInterval)
            {
                Interlocked.Exchange(ref _outstandingCheckInFlight, 0);
                Log.CheckNotReadyToRunYet(s_logger);
                return;
            }

            //Record the time now, not when the queued check starts, so a burst of posts within the interval
            //queues one check
            _lastOutStandingMessageCheckAt = now;

            //This is expensive, so use a background thread. Task.Run uses TaskScheduler.Default and does not carry the
            //caller's SynchronizationContext. That keeps the blocking call on the async outbox in
            //OutstandingMessagesCheck from deadlocking the pump, so do not run it inline on the caller's thread.
            //The flag is released when the check ends, however it ends
            Task.Run(() =>
            {
                try
                {
                    OutstandingMessagesCheck(requestContext);
                }
                finally
                {
                    Interlocked.Exchange(ref _outstandingCheckInFlight, 0);
                }
            });

            //Logged after the check is queued, so a logger that throws cannot leave the flag claimed
            Log.RunningOutstandingMessageCheck(s_logger, now, timeSinceLastCheck.TotalSeconds);
        }

        /// <summary>
        /// Configure the callbacks for the producers 
        /// </summary>
        private void ConfigureCallbacks(RequestContext requestContext)
        {
            //Only register one, to avoid two callbacks where we support both interfaces on a producer
            foreach (var producer in _producerRegistry.Producers)
            {
                switch (producer)
                {
                    case IAmAMessageProducerAsync producerAsync:
                        ConfigureAsyncPublisherCallbackMaybe(producerAsync, requestContext);
                        break;
                    case IAmAMessageProducerSync producerSync:
                        ConfigurePublisherCallbackMaybe(producerSync, requestContext);
                        break;
                }
            }
        }

        /// <summary>
        /// If a producer supports a callback then we can use this to mark a message as dispatched in an asynchronous
        /// Outbox
        /// </summary>
        /// <param name="producer">The producer to add a callback for</param>
        /// <param name="requestContext">The request context for the pipeline</param>
        /// <returns></returns>
        private void ConfigureAsyncPublisherCallbackMaybe(IAmAMessageProducerAsync producer, RequestContext requestContext)
        {
            var channel = _notifications?.ChannelFor(producer);

            if (producer is ISupportPublishConfirmationAsync { UseAsyncPublishConfirmation: true } asyncConfirmingProducer)
            {
                asyncConfirmingProducer.OnMessagePublishedAsync += result =>
                    HandleAsyncPublishConfirmation(result, requestContext, channel);
                return;
            }

            if (producer is ISupportPublishConfirmation confirmingProducer)
            {
                // Discard, not async void: HandleAsyncPublishConfirmation catches its own faults, and a
                // discarded task cannot tear down the raising thread the way an async void throw would.
                confirmingProducer.OnMessagePublished += result => _ = HandleAsyncPublishConfirmation(result, requestContext, channel);
            }
        }

        private async Task HandleAsyncPublishConfirmation(
            PublishConfirmationResult result, RequestContext requestContext, OutboxNotificationChannel? channel)
        {
            var confirmationSpan = StartConfirmationSpan(result);

            try
            {
                if (result.Success)
                {
                    Log.SentMessage(s_logger, result.MessageId.Value);
                    // A Call sent via CallViaExternalBus has no outbox row: marking it dispatched
                    // throws on stores that require the row (DynamoDB, Firestore) and turns every
                    // confirmed Call into a false MarkDispatchedFailed. CallViaExternalBus records
                    // its ids before the send; skip the mark for those.
                    if (TryRemoveCallConfirmation(result.MessageId))
                    {
                        Log.SkippedMarkDispatchedForCall(s_logger, result.MessageId.Value,
                            result.Topic?.Value ?? string.Empty);
                        return;
                    }
                    if (_asyncOutbox != null)
                    {
                        // Explicitly re-parent the MarkDispatched DB span to the confirmation
                        // span (S2): CreateDbSpan parents from requestContext.Span, so we pass a
                        // per-callback copy whose Span is S2 rather than relying on the ambient
                        // Activity.Current fallback (C-6). A copy is required because
                        // RequestContext.Span is thread-keyed and its setter ignores null, so we
                        // must not mutate the shared construction-time context.
                        var dispatchedContext = (RequestContext)requestContext.CreateCopy();
                        dispatchedContext.Span = confirmationSpan;
                        DateTimeOffset? dispatchedAt = null;
                        var marked = await ExecuteWithResiliencePipelineAsync(
                            async ct =>
                            {
                                dispatchedAt = _timeProvider.GetUtcNow();
                                await _asyncOutbox.MarkDispatchedAsync(result.MessageId, dispatchedContext, dispatchedAt.Value,
                                    cancellationToken: ct);
                            },
                            dispatchedContext
                        );
                        if (marked.Succeeded && dispatchedAt.HasValue)
                        {
                            RecordClearedOnConfirmation(result, dispatchedAt.Value);
                        }
                        else
                        {
                            UntrackPendingConfirmation(result.MessageId);
                            if (marked.Error is not null)
                                RaiseMarkDispatchedFailed(channel, result, marked.Error);
                        }
                    }
                    else
                    {
                        UntrackPendingConfirmation(result.MessageId);
                    }
                }
                else
                {
                    RaiseConfirmationFailed(channel, result);
                    UntrackPendingConfirmation(result.MessageId);
                    Log.ConfirmationFailed(s_logger, result.MessageId.Value, result.Topic?.Value ?? string.Empty);
                    // Trip the breaker on the wire topic (result.Topic == message.Header.Topic),
                    // not the Publication topic — exact parity with the non-confirmation send
                    // failure path (see DispatchAsync). TripTopic safely no-ops on null/empty.
                    TripTopic(result.Topic);
                }
            }
            catch (Exception ex)
            {
                if (result.Success)
                    RaiseMarkDispatchedFailed(channel, result, ex);
                // The callback must not allow a failed dispatch update to crash the producer. The
                // message remains undispatched, so the Sweeper will retry it.
                Log.ConfirmationDispatchError(s_logger, result.MessageId.Value, result.Topic?.Value ?? string.Empty, ex);
            }
            finally
            {
                EndConfirmationSpan(confirmationSpan);
            }
        }

        /// <summary>
        /// Emit a standalone confirmation span FIRST on every confirmation callback (success or
        /// failure). It links back to the original publish span (when its context was captured at
        /// send time) rather than reopening it, and degrades to no link when the context is absent.
        /// The observability work is isolated in try/catch so a tracing fault can never destabilise
        /// the producer thread (NFR-4); end the span via <see cref="EndConfirmationSpan"/> in the
        /// callback's finally so it starts and stops within the callback (NFR-2).
        /// </summary>
        private Activity? StartConfirmationSpan(PublishConfirmationResult result)
        {
            try
            {
                var links = result.PublishSpanContext is { } publishContext
                    ? new[] { new ActivityLink(publishContext) }
                    : null;
                return _tracer?.CreateConfirmationSpan(
                    result.MessageId, result.Topic, result.Success, links);
            }
            catch (Exception ex)
            {
                Log.ConfirmationObservabilityFault(s_logger, ex);
                return null;
            }
        }

        private void EndConfirmationSpan(Activity? confirmationSpan)
        {
            try
            {
                // End via the tracer so its TimeProvider stamps the end consistently with the start.
                _tracer?.EndSpan(confirmationSpan);
            }
            catch (Exception ex)
            {
                Log.ConfirmationObservabilityFault(s_logger, ex);
            }
        }

        /// <summary>
        /// If a producer supports a callback then we can use this to mark a message as dispatched in a synchronous
        /// Outbox
        /// </summary>
        /// <param name="producer">The producer to add a callback for</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        private bool ConfigurePublisherCallbackMaybe(IAmAMessageProducerSync producer, RequestContext requestContext)
        {
            var channel = _notifications?.ChannelFor(producer);

            if (producer is ISupportPublishConfirmation producerSync)
            {
                producerSync.OnMessagePublished += delegate(PublishConfirmationResult result)
                {
                    var confirmationSpan = StartConfirmationSpan(result);

                    try
                    {
                        if (result.Success)
                        {
                            Log.SentMessage(s_logger, result.MessageId.Value);

                            // A Call sent via CallViaExternalBus has no outbox row: marking it dispatched
                            // throws on stores that require the row (DynamoDB, Firestore) and turns every
                            // confirmed Call into a false MarkDispatchedFailed. CallViaExternalBus records
                            // its ids before the send; skip the mark for those.
                            if (TryRemoveCallConfirmation(result.MessageId))
                            {
                                Log.SkippedMarkDispatchedForCall(s_logger, result.MessageId.Value,
                                    result.Topic?.Value ?? string.Empty);
                                return;
                            }

                            if (_outBox != null)
                            {
                                // Explicitly re-parent the MarkDispatched DB span to the confirmation
                                // span (S2): CreateDbSpan parents from requestContext.Span, so we pass a
                                // per-callback copy whose Span is S2 rather than relying on the ambient
                                // Activity.Current fallback (C-6). A copy is required because
                                // RequestContext.Span is thread-keyed and its setter ignores null, so we
                                // must not mutate the shared construction-time context.
                                var dispatchedContext = (RequestContext)requestContext.CreateCopy();
                                dispatchedContext.Span = confirmationSpan;
                                DateTimeOffset? dispatchedAt = null;
                                var markFailure = TryExecuteWithResiliencePipeline(
                                    () =>
                                    {
                                        dispatchedAt = _timeProvider.GetUtcNow();
                                        _outBox.MarkDispatched(result.MessageId, dispatchedContext, dispatchedAt.Value);
                                    },
                                    dispatchedContext);
                                if (markFailure is null && dispatchedAt.HasValue)
                                {
                                    RecordClearedOnConfirmation(result, dispatchedAt.Value);
                                }
                                else
                                {
                                    UntrackPendingConfirmation(result.MessageId);
                                    if (markFailure is not null)
                                        RaiseMarkDispatchedFailed(channel, result, markFailure);
                                }
                            }
                            else
                            {
                                UntrackPendingConfirmation(result.MessageId);
                            }
                        }
                        else
                        {
                            RaiseConfirmationFailed(channel, result);
                            UntrackPendingConfirmation(result.MessageId);
                            Log.ConfirmationFailed(s_logger, result.MessageId.Value, result.Topic?.Value ?? string.Empty);
                            // Trip the breaker on the wire topic (result.Topic == message.Header.Topic),
                            // not the Publication topic — exact parity with the non-confirmation send
                            // failure path (see DispatchAsync). TripTopic safely no-ops on null/empty.
                            TripTopic(result.Topic);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (result.Success)
                            RaiseMarkDispatchedFailed(channel, result, ex);
                        // This callback runs on the producer's invoking (broker/threadpool) thread; an
                        // exception that escapes it can tear down that thread. Keep the safety LOCAL and obvious
                        // rather than relying on ExecuteWithResiliencePipeline happening to absorb the
                        // MarkDispatched path — a throwing breaker, logger or context copy must not be able to
                        // crash the producer. The message is left un-dispatched, so the Sweeper will retry it
                        // (C-1); we log at Warning, not Error, because nothing is lost.
                        Log.ConfirmationDispatchError(s_logger, result.MessageId.Value, result.Topic?.Value ?? string.Empty, ex);
                    }
                    finally
                    {
                        EndConfirmationSpan(confirmationSpan);
                    }
                };
                return true;
            }

            return false;
        }

        private IAmAMessageProducer LookupProducer(Message message, RequestContext requestContext)
        {
            var topic = message.ProducerLookupTopic();
            if (message.ProducerLookupType() is { } lookupType)
                return _producerRegistry.LookupBy(topic, lookupType);
            return _producerRegistry.LookupBy(topic, message.Header.Type, requestContext);
        }

        private IAmAMessageProducer? LookupProducerOrSkipInSweep(
            Func<IAmAMessageProducer> lookup,
            RoutingKey wireTopic,
            OutboxClearSource clearSource,
            DispatchSpans dispatchSpans)
        {
            try
            {
                return lookup();
            }
            catch (ConfigurationException ex) when (clearSource == OutboxClearSource.Sweeper && _producerRegistry.Producers.Any())
            {
                Log.NoMatchingProducerForTopic(s_logger, wireTopic.Value, ex);
                dispatchSpans.RecordError(_tracer, ex);
                TripTopic(wireTopic);
                return null;
            }
        }

        private void Dispatch(IEnumerable<Message> posts, RequestContext requestContext, OutboxClearSource clearSource, Dictionary<string, object>? args = null)
        {
            var parentSpan = requestContext.Span;
            var producerSpans = new ConcurrentDictionary<string, Activity>();
            try
            {
                if (_outBox is null) throw new ArgumentException(NoSyncOutboxError);
                foreach (var message in posts)
                {
                    // Log the wire topic (Header.Topic) — where the message is going. Producer
                    // lookup uses Message.ProducerLookupTopic, which may differ from Header.Topic when
                    // a mapper overrode it (e.g. Reply messages routed to a dynamic reply address).
                    Log.DecoupledInvocationOfMessage(s_logger, message.Header.Topic.Value, message.Id.Value);

                    var producer = LookupProducer(message, requestContext);
                    var span = _tracer?.CreateProducerSpan(producer.Publication, message, requestContext.Span,
                        _instrumentationOptions);
                    producer.Span = span;
                    if (span != null) producerSpans.TryAdd(message.Id.Value, span);

                    if (producer is IAmAMessageProducerSync producerSync)
                    {
                        if (producer is ISupportPublishConfirmation)
                        {
                            // mark dispatch handled by a callback - set in constructor
                            // register before sending: the confirmation can arrive before Send returns
                            TrackPendingConfirmation(message, clearSource);
                            var confirmingFailure = TryExecuteWithResiliencePipeline(
                                () => { producerSync.Send(message); },
                                requestContext, message);
                            if (confirmingFailure is not null)
                            {
                                RaiseSendFailed(producer, message, confirmingFailure);
                                UntrackPendingConfirmation(message.Id);
                            }
                        }
                        else
                        {
                            var failure = TryExecuteWithResiliencePipeline(
                                () => { producerSync.Send(message); },
                                requestContext, message
                            );
                            if (failure is not null)
                            {
                                RaiseSendFailed(producer, message, failure);
                            }
                            else
                            {
                                DateTimeOffset? dispatchedAt = null;
                                var markFailure = TryExecuteWithResiliencePipeline(
                                    () =>
                                    {
                                        dispatchedAt = _timeProvider.GetUtcNow();
                                        _outBox.MarkDispatched(message.Id, requestContext, dispatchedAt.Value, args);
                                    },
                                    requestContext
                                );
                                if (markFailure is not null)
                                    RaiseMarkDispatchedFailed(producer, message.Id, message.Header.Topic, markFailure);
                                else if (dispatchedAt.HasValue)
                                    RecordCleared(message.Header.Topic, clearSource, message.Header.TimeStamp, dispatchedAt.Value);
                            }
                        }
                    }
                    else
                        throw new InvalidOperationException("No sync message producer defined.");

                    Activity.Current = parentSpan;
                    producer.Span = null;
                }
            }
            finally
            {
                _tracer?.EndSpans(producerSpans);
            }
        }

        private async Task<int> BulkDispatchAsync(
            IEnumerable<Message> posts,
            RequestContext requestContext,
            OutboxClearSource clearSource,
            bool continueOnCapturedContext,
            CancellationToken cancellationToken,
            DispatchSpans dispatchSpans,
            IAmATripBatch? trips)
        {
            var encodingFailures = 0;
            var parentSpan = requestContext.Span;
            var producerSpans = new ConcurrentDictionary<string, Activity>();

            //Chunk into Topics
            try
            {
                if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);
                // Group by (wire topic, producer-lookup topic, lookup type) so a batch is guaranteed
                // to resolve to a single producer — messages with the same wire topic but
                // different ProducerTopic bag values land in separate batches. As in LookupProducer,
                // the lookup type falls back to Header.Type when there is no ProducerType bag entry.
                var messagesByTopic = posts.GroupBy(m => (WireTopic: m.Header.Topic, LookupTopic: m.ProducerLookupTopic(), LookupType: m.ProducerLookupType() ?? m.Header.Type));

                foreach (var topicBatch in messagesByTopic)
                {
                    var producer = LookupProducerOrSkipInSweep(
                        () => _producerRegistry.LookupBy(topicBatch.Key.LookupTopic, topicBatch.Key.LookupType),
                        topicBatch.Key.WireTopic, clearSource, dispatchSpans);
                    if (producer is null) continue;

                    var span = _tracer?.CreateProducerSpan(producer.Publication, null, requestContext.Span,
                        _instrumentationOptions);

                    if (span is not null)
                    {
                        producer.Span = span;
                        // Key is only used for uniqueness until EndSpans runs; a Uuid avoids
                        // any risk of collision from composing topic strings.
                        producerSpans.TryAdd(Uuid.NewAsString(), span);
                    }

                    var spans = dispatchSpans with { Producer = span };
                    try
                    {
                        if (producer is not IAmABulkMessageProducerAsync bulkMessageProducer)
                            throw new InvalidOperationException("No async bulk message producer defined.");

                        var messages = topicBatch.ToArray();

                        Log.BulkDispatchingMessages(s_logger, messages.Length, topicBatch.Key.WireTopic.Value);

                        Dictionary<string, DateTimeOffset>? createdAtById = null;
                        if (_outboxMeter is { Enabled: true })
                        {
                            createdAtById = new Dictionary<string, DateTimeOffset>(messages.Length, StringComparer.Ordinal);
                            foreach (var m in messages)
                                createdAtById[m.Id.Value] = m.Header.TimeStamp;
                        }

                        var (batches, rejected) = await PrepareBatchesAsync(bulkMessageProducer, messages, spans, continueOnCapturedContext, cancellationToken)
                            .ConfigureAwait(continueOnCapturedContext);
                        encodingFailures += rejected;
                        foreach (var batch in batches)
                        {
                            // register before sending: the confirmation can arrive before SendAsync returns
                            if (producer is ISupportPublishConfirmation && _outboxMeter is { Enabled: true })
                            {
                                foreach (var id in batch.Ids())
                                {
                                    createdAtById ??= messages.ToDictionary(m => m.Id.Value, m => m.Header.TimeStamp, StringComparer.Ordinal);
                                    TrackPendingConfirmation(
                                        id, clearSource, createdAtById.TryGetValue(id.Value, out var created) ? created : null);
                                }
                            }

                            var sent = await ExecuteWithResiliencePipelineAsync(
                                    async ct => await bulkMessageProducer.SendAsync(batch, ct)
                                        .ConfigureAwait(continueOnCapturedContext),
                                    requestContext,
                                    continueOnCapturedContext,
                                    cancellationToken, spans, batch: batch
                                )
                                .ConfigureAwait(continueOnCapturedContext);

                            if (sent.Fault is not null)
                                RaiseBatchSendFailed(producer, batch, sent.Fault);

                            if (producer is not ISupportPublishConfirmation && sent.Succeeded)
                            {
                                foreach (var successfulMessage in batch.Ids())
                                {
                                    DateTimeOffset? dispatchedAt = null;
                                    var marked = await ExecuteWithResiliencePipelineAsync(async ct =>
                                        {
                                            dispatchedAt = _timeProvider.GetUtcNow();
                                            await _asyncOutbox.MarkDispatchedAsync(
                                                successfulMessage, requestContext, dispatchedAt.Value,
                                                cancellationToken: ct
                                            );
                                        },
                                        requestContext,
                                        cancellationToken: cancellationToken, dispatchSpans: spans
                                    );
                                    if (marked.Error is not null)
                                    {
                                        RaiseMarkDispatchedFailed(producer, successfulMessage, topicBatch.Key.WireTopic, marked.Error);
                                    }
                                    else if (marked.Succeeded && dispatchedAt.HasValue)
                                    {
                                        createdAtById?.TryGetValue(successfulMessage.Value, out var createdAt);
                                        RecordCleared(
                                            topicBatch.Key.WireTopic,
                                            clearSource,
                                            createdAtById is not null && createdAtById.TryGetValue(successfulMessage.Value, out var ct) ? ct : null,
                                            dispatchedAt.Value);
                                    }
                                }
                            }

                            if (!sent.Succeeded)
                            {
                                foreach (var id in batch.Ids()) UntrackPendingConfirmation(id);
                                if (sent.EncodingFailed) encodingFailures += batch.Ids().Count();
                                else if (sent.Failed) TripTopic(batch.RoutingKey, trips);
                            }
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        spans.RecordCancellation();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        spans.RecordError(_tracer, ex);
                        throw;
                    }
                }
            }
            finally
            {
                _tracer?.EndSpans(producerSpans);
                requestContext.Span = parentSpan;
            }
            return encodingFailures;
        }

        private async Task<(IEnumerable<IAmAMessageBatch> Batches, int Rejected)> PrepareBatchesAsync(IAmABulkMessageProducerAsync producer,
            Message[] messages, DispatchSpans spans, bool continueOnCapturedContext, CancellationToken cancellationToken)
        {
            try
            {
                var batches = await producer.CreateBatchesAsync(messages, cancellationToken).ConfigureAwait(continueOnCapturedContext);
                return (batches as IReadOnlyCollection<IAmAMessageBatch> ?? batches.ToArray(), 0);
            }
            catch (WireMappingException)
            {
                // Batch construction precedes publication. Isolate the invalid rows before any send.
                var valid = new List<IAmAMessageBatch>();
                var rejected = 0;
                foreach (var message in messages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        valid.AddRange(await producer.CreateBatchesAsync([message], cancellationToken).ConfigureAwait(continueOnCapturedContext));
                    }
                    catch (WireMappingException ex)
                    {
                        rejected++;
                        Log.UnencodableOutboxMessage(s_logger, message.Id.Value, message.Header.Topic.Value, ex);
                        spans.RecordError(_tracer, ex);
                    }
                }
                return (valid, rejected);
            }
        }

        private async Task<int> DispatchAsync(
            IEnumerable<Message> posts,
            RequestContext requestContext,
            OutboxClearSource clearSource,
            bool continueOnCapturedContext,
            CancellationToken cancellationToken,
            DispatchSpans dispatchSpans,
            IAmATripBatch? trips)
        {
            var encodingFailures = 0;
            var parentSpan = requestContext.Span;
            var producerSpans = new ConcurrentDictionary<string, Activity>();

            try
            {
                if (_asyncOutbox is null) throw new ArgumentException(NoAsyncOutboxError);
                foreach (var message in posts)
                {
                    // Log the wire topic (Header.Topic) — where the message is going. Producer
                    // lookup uses Message.ProducerLookupTopic, which may differ from Header.Topic when
                    // a mapper overrode it (e.g. Reply messages routed to a dynamic reply address).
                    Log.DecoupledInvocationOfMessage(s_logger, message.Header.Topic.Value, message.Id.Value);

                    var producer = LookupProducerOrSkipInSweep(
                        () => LookupProducer(message, requestContext),
                        message.Header.Topic, clearSource, dispatchSpans);
                    if (producer is null) continue;

                    var span = _tracer?.CreateProducerSpan(producer.Publication, message, parentSpan,
                        _instrumentationOptions);
                    producer.Span = span;
                    if (span != null) producerSpans.TryAdd(message.Id.Value, span);

                    var spans = dispatchSpans with { Producer = span };
                    if (producer is IAmAMessageProducerAsync producerAsync)
                    {
                        // register before sending: the confirmation can arrive before SendAsync returns
                        if (producer is ISupportPublishConfirmation)
                            TrackPendingConfirmation(message, clearSource);

                        var sent = await ExecuteWithResiliencePipelineAsync(
                                async ct => await producerAsync.SendAsync(message, ct)
                                    .ConfigureAwait(continueOnCapturedContext),
                                requestContext,
                                continueOnCapturedContext,
                                cancellationToken, spans, message
                            )
                            .ConfigureAwait(continueOnCapturedContext);

                        if (sent.Fault is not null)
                            RaiseSendFailed(producer, message, sent.Fault);

                        if (!sent.Succeeded) UntrackPendingConfirmation(message.Id);

                        if (producer is not ISupportPublishConfirmation && sent.Succeeded)
                        {
                            DateTimeOffset? dispatchedAt = null;
                            var marked = await ExecuteWithResiliencePipelineAsync(
                                async ct =>
                                {
                                    dispatchedAt = _timeProvider.GetUtcNow();
                                    await _asyncOutbox.MarkDispatchedAsync(
                                        message.Id, requestContext, dispatchedAt.Value,
                                        cancellationToken: ct
                                    );
                                },
                                requestContext,
                                cancellationToken: cancellationToken, dispatchSpans: spans
                            );
                            if (marked.Error is not null)
                                RaiseMarkDispatchedFailed(producer, message.Id, message.Header.Topic, marked.Error);
                            else if (marked.Succeeded && dispatchedAt.HasValue)
                                RecordCleared(message.Header.Topic, clearSource, message.Header.TimeStamp, dispatchedAt.Value);
                        }

                        if (sent.EncodingFailed) encodingFailures++;
                        else if (sent.Failed) TripTopic(message.Header.Topic, trips);
                    }
                    else
                        throw new InvalidOperationException("No async message producer defined.");
                }
            }
            finally
            {
                _tracer?.EndSpans(producerSpans);
                requestContext.Span = parentSpan;
            }
            return encodingFailures;
        }

        private Message MapMessage<TRequest>(TRequest request, RequestContext requestContext)
            where TRequest : class, IRequest
        {
            var publication = _publicationFinder.Find<TRequest>(_producerRegistry, requestContext);
            if (publication == null)
            {
                throw new ConfigurationException($"No publication found for request {request.GetType().Name}");
            }

            Message message;
            if (_transformPipelineBuilder.HasPipeline<TRequest>())
            {
                var pipeline = _transformPipelineBuilder.BuildWrapPipeline<TRequest>();
                try
                {
                    message = pipeline.Wrap(request, requestContext, publication);
                }
                finally
                {
                    //Release the pipeline after the message is built. A throwing mapper/transform release
                    //must not abort a send whose message has already been produced, so it is logged, not
                    //surfaced to the caller.
                    ReleasePipeline(pipeline, request.Id);
                }
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(request), "No message mapper defined for request");
            }

            return message;
        }

        private static void ReleasePipeline(IDisposable pipeline, Id requestId)
        {
            try
            {
                pipeline.Dispose();
            }
            catch (Exception releaseException)
            {
                Log.FailedToReleasePipeline(s_logger, releaseException, requestId.Value);
            }
        }

        private static async ValueTask ReleasePipelineAsync(IAsyncDisposable pipeline, Id requestId)
        {
            try
            {
                await pipeline.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception releaseException)
            {
                Log.FailedToReleasePipeline(s_logger, releaseException, requestId.Value);
            }
        }

        private async Task<Message> MapMessageAsync<TRequest>(
            TRequest request,
            RequestContext requestContext,
            CancellationToken cancellationToken
        )
            where TRequest : class, IRequest
        {
            var publication = _publicationFinder.Find<TRequest>(_producerRegistry, requestContext);
            if (publication == null)
            {
                throw new ConfigurationException($"No publication found for request {request.GetType().Name}");
            }

            Message message;
            if (_transformPipelineBuilderAsync.HasPipeline<TRequest>())
            {
                //release asynchronously: when a handler drives this from the Proactor pump the dispose
                //runs on the single-threaded pump context, so an IAsyncDisposable mapper/transform must be
                //awaited rather than blocked on
                var pipeline = _transformPipelineBuilderAsync.BuildWrapPipeline<TRequest>();
                try
                {
                    message = await pipeline.WrapAsync(request, requestContext, publication, cancellationToken);
                }
                finally
                {
                    //Release after the message is built. A throwing mapper/transform release must not abort
                    //a send whose message has already been produced, so it is logged, not surfaced.
                    await ReleasePipelineAsync(pipeline, request.Id).ConfigureAwait(false);
                }
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(request), "No message mapper defined for request");
            }

            return message;
        }

        private void OutstandingMessagesCheck(RequestContext? requestContext)
        {
            Log.BeginCountOfOutstandingMessages(s_logger);
            try
            {
                // Only count up to one more than the limit. CheckOutstandingMessages never queues this check at -1 (no
                // limit), so the outbox's default ceiling only applies to a limit below -1
                var maxCount = _maxOutStandingMessages >= 0 ? _maxOutStandingMessages + 1 : DefaultOutstandingCountCeiling;

                if (_outBox != null)
                {
                    _outStandingCount = _outBox
                        .GetOutstandingMessageCount(
                            _maxOutStandingCheckInterval,
                            requestContext,
                            maxCount,
                            args: _outBoxBag
                        );

                    return;
                }

                if (_asyncOutbox != null)
                {
                    // Blocking holds this pool thread but never the pump: this runs inside the Task.Run in
                    // CheckOutstandingMessages, with no SynchronizationContext, and the caller never waits for that task
                    _outStandingCount = _asyncOutbox
                        .GetOutstandingMessageCountAsync(
                            _maxOutStandingCheckInterval,
                            requestContext,
                            maxCount,
                            args: _outBoxBag
                        )
                        .GetAwaiter()
                        .GetResult();

                    return;
                }

                _outStandingCount = 0;
            }
            catch (Exception ex)
            {
                //if we can't talk to the outbox, swallow the exception on this thread
                Log.ErrorGettingOutstandingMessageCount(s_logger, ex);
                _outStandingCount = 0;
            }
            finally
            {
                Log.CurrentOutstandingCount(s_logger, _outStandingCount);
            }
        }

        private bool ExecuteWithResiliencePipeline(Action action, RequestContext? requestContext)
            => TryExecuteWithResiliencePipeline(action, requestContext) is null;

        private Exception? TryExecuteWithResiliencePipeline(Action action, RequestContext? requestContext, Message? message = null)
        {
            var resiliencePipeline = _resiliencePipelineRegistry.GetPipeline(CommandProcessor.OutboxProducer);

            try
            {
                if (requestContext?.ResilienceContext != null)
                {
                    resiliencePipeline.Execute(_ => action(), requestContext.ResilienceContext);
                }
                else
                {
                    resiliencePipeline.Execute(action);
                }
                
                return null;
            }
            catch (WireMappingException ex) when (message != null)
            {
                Log.UnencodableOutboxMessage(s_logger, message.Id.Value, message.Header.Topic.Value, ex);
                return ex;
            }
            catch (Exception ex)
            {
                Log.ExceptionWhilstTryingToPublishMessage(s_logger, ex);
                CheckOutstandingMessages(requestContext);
                return ex;
            }
        }

        private async Task<OutboxAttempt> ExecuteWithResiliencePipelineAsync(
            Func<CancellationToken, Task> send,
            RequestContext? requestContext,
            bool continueOnCapturedContext = true,
            CancellationToken cancellationToken = default,
            DispatchSpans dispatchSpans = default,
            Message? message = null,
            IAmAMessageBatch? batch = null)
        {
            var resiliencePipeline = _resiliencePipelineRegistry.GetPipeline(CommandProcessor.OutboxProducer);

            var suppliedContext = requestContext?.ResilienceContext;
            var callerToken = suppliedContext?.CancellationToken ?? cancellationToken;

            try
            {
                if (suppliedContext != null)
                {
                    await resiliencePipeline
                        .ExecuteAsync(async context => await send(context.CancellationToken), suppliedContext)
                        .ConfigureAwait(continueOnCapturedContext);
                }
                else
                {
                    // Polly awaits with its context's ContinueOnCapturedContext, so pass the caller's choice through.
                    var resilienceContext = ResilienceContextPool.Shared.Get(continueOnCapturedContext, cancellationToken);
                    try
                    {
                        await resiliencePipeline
                            .ExecuteAsync(async context => await send(context.CancellationToken), resilienceContext)
                            .ConfigureAwait(continueOnCapturedContext);
                    }
                    finally
                    {
                        ResilienceContextPool.Shared.Return(resilienceContext);
                    }
                }
                
                return new OutboxAttempt(true);
            }
            catch (WireMappingException ex) when (message != null || batch != null)
            {
                if (message != null)
                    Log.UnencodableOutboxMessage(s_logger, message.Id.Value, message.Header.Topic.Value, ex);
                else
                    Log.UnencodableOutboxBatch(s_logger, batch!.RoutingKey.Value, string.Join(", ", batch.Ids()), ex);
                dispatchSpans.RecordError(_tracer, ex);
                return new OutboxAttempt(false, Fault: ex);
            }
            catch (OperationCanceledException ex) when (callerToken.IsCancellationRequested)
            {
                dispatchSpans.RecordCancellation();
                CheckOutstandingMessages(requestContext);
                return new OutboxAttempt(false, ex);
            }
            catch (Exception ex)
            {
                Log.ExceptionWhilstTryingToPublishMessage(s_logger, ex);
                CheckOutstandingMessages(requestContext);
                dispatchSpans.RecordError(_tracer, ex);
                return new OutboxAttempt(false, Fault: ex);
            }
        }

        private readonly record struct OutboxAttempt(
            bool Succeeded, OperationCanceledException? Cancellation = null, Exception? Fault = null)
        {
            public bool Failed => !Succeeded && Cancellation is null;

            public bool EncodingFailed => Fault is WireMappingException;

            public Exception? Error => (Exception?)Cancellation ?? Fault;

            public ChannelFailureException WriteFailure(string message) => Cancellation is null
                ? new ChannelFailureException(message)
                : new ChannelFailureException(message, Cancellation);
        }

        private readonly record struct DispatchSpans(Activity? Clear, Activity? Batch = null, Activity? Producer = null)
        {
            public void RecordCancellation()
            {
                BrighterTracer.RecordCancellation(Producer);
                BrighterTracer.RecordCancellation(Clear);
                BrighterTracer.RecordCancellation(Batch);
            }

            public void RecordError(IAmABrighterTracer? tracer, Exception error)
            {
                if (Producer is not null) tracer?.AddExceptionToSpan(Producer, [error]);
                if (Clear is not null) tracer?.AddExceptionToSpan(Clear, [error]);
                if (Batch is not null) tracer?.AddExceptionToSpan(Batch, [error]);
            }
        }

        private void RaiseBatchSendFailed(IAmAMessageProducer producer, IAmAMessageBatch batch, Exception failure)
        {
            var channel = _notifications?.ChannelFor(producer);
            if (channel is null) return;

            try
            {
                foreach (var id in batch.Ids())
                {
                    channel.Raise(
                        id, batch.RoutingKey, OutboxNotificationKind.SendFailed, failure, _timeProvider.GetUtcNow());
                }
            }
            catch (Exception ex)
            {
                LogBatchRaiseFault(channel, ex);
            }
        }

        private static void LogBatchRaiseFault(OutboxNotificationChannel channel, Exception ex)
        {
            try
            {
                Log.BatchRaiseFaulted(s_logger, channel.Key.RoutingKey, channel.Key.Type, ex.GetType().FullName);
            }
            catch (Exception)
            {
            }
        }

        private void RaiseSendFailed(IAmAMessageProducer producer, Message message, Exception failure)
        {
            _notifications?.ChannelFor(producer)?.Raise(
                message.Id, message.Header.Topic, OutboxNotificationKind.SendFailed, failure, _timeProvider.GetUtcNow());
        }

        private void RaiseConfirmationFailed(OutboxNotificationChannel? channel, PublishConfirmationResult result)
        {
            channel?.Raise(
                result.MessageId, result.Topic, OutboxNotificationKind.ConfirmationFailed, null, _timeProvider.GetUtcNow());
        }

        private void RaiseMarkDispatchedFailed(OutboxNotificationChannel? channel, PublishConfirmationResult result, Exception failure)
        {
            channel?.Raise(
                result.MessageId, result.Topic, OutboxNotificationKind.MarkDispatchedFailed, failure, _timeProvider.GetUtcNow());
        }

        private void RaiseMarkDispatchedFailed(IAmAMessageProducer producer, Id messageId, RoutingKey topic, Exception failure)
        {
            _notifications?.ChannelFor(producer)?.Raise(
                messageId, topic, OutboxNotificationKind.MarkDispatchedFailed, failure, _timeProvider.GetUtcNow());
        }

        private void TripTopic(RoutingKey? routingKey, IAmATripBatch? trips = null)
        {
            if (RoutingKey.IsNullOrEmpty(routingKey)) return;

            if (trips is not null)
                trips.TripTopic(routingKey);
            else
                _outboxCircuitBreaker?.TripTopic(routingKey);
        }

        private void RecordAdded(Message message)
        {
            if (_outboxMeter is not { Enabled: true }) return;
            try { _outboxMeter.AddMessageAdded(message.Header.Topic); }
            catch (Exception ex) { Log.OutboxMetricsFault(s_logger, ex); }
        }

        private void TrackPendingConfirmation(Message message, OutboxClearSource clearSource)
            => TrackPendingConfirmation(message.Id, clearSource, message.Header.TimeStamp);

        private void TrackPendingConfirmation(Id messageId, OutboxClearSource clearSource, DateTimeOffset? createdAt)
        {
            if (_outboxMeter is not { Enabled: true }) return;
            lock (_pendingConfirmations)
            {
                if (!_pendingConfirmations.TryGetValue(messageId.Value, out var pending))
                    _pendingConfirmations[messageId.Value] = pending = new();
                pending.Enqueue((clearSource, createdAt));
            }
        }

        private void UntrackPendingConfirmation(Id messageId)
            => TryTakePendingConfirmation(messageId, out _);

        private bool TryTakePendingConfirmation(
            Id messageId, out (OutboxClearSource ClearSource, DateTimeOffset? CreatedAt) entry)
        {
            lock (_pendingConfirmations)
            {
                if (!_pendingConfirmations.TryGetValue(messageId.Value, out var pending))
                {
                    entry = default;
                    return false;
                }

                entry = pending.Dequeue();
                if (pending.Count == 0) _pendingConfirmations.Remove(messageId.Value);
                return true;
            }
        }

        private void RecordClearedOnConfirmation(PublishConfirmationResult result, DateTimeOffset dispatchedAt)
        {
            if (!TryTakePendingConfirmation(result.MessageId, out var pending)) return;
            RecordCleared(result.Topic ?? RoutingKey.Empty, pending.ClearSource, pending.CreatedAt, dispatchedAt);
        }

        private void TrackCallConfirmation(Id messageId)
        {
            lock (_callConfirmationsLock)
            {
                _callConfirmations.Add(messageId.Value);
            }
        }

        private bool TryRemoveCallConfirmation(Id messageId)
        {
            lock (_callConfirmationsLock)
            {
                return _callConfirmations.Remove(messageId.Value);
            }
        }

        private void UntrackCallConfirmation(Id messageId)
        {
            lock (_callConfirmationsLock)
            {
                _callConfirmations.Remove(messageId.Value);
            }
        }

        private void RecordCleared(
            RoutingKey destination,
            OutboxClearSource clearSource,
            DateTimeOffset? createdAt,
            DateTimeOffset dispatchedAt)
        {
            if (_outboxMeter is not { Enabled: true }) return;
            try
            {
                _outboxMeter.AddMessageCleared(destination, clearSource);
                if (createdAt is { } created)
                {
                    var wait = dispatchedAt - created;
                    _outboxMeter.RecordPublishDuration(
                        wait < TimeSpan.Zero ? TimeSpan.Zero : wait, destination, clearSource);
                }
            }
            catch (Exception ex) { Log.OutboxMetricsFault(s_logger, ex); }
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Information, "Found {NumberOfMessages} to clear out of amount {AmountToClear}")]
            public static partial void FoundMessagesToClear(ILogger logger, int numberOfMessages, int amountToClear);

            [LoggerMessage(LogLevel.Warning, "Failed to release the transform pipeline for request {Id}; the message was mapped successfully and is unaffected")]
            public static partial void FailedToReleasePipeline(ILogger logger, Exception ex, string id);
            
            [LoggerMessage(LogLevel.Debug, "Time since last check is {SecondsSinceLastCheck} seconds")]
            public static partial void TimeSinceLastCheck(ILogger logger, double secondsSinceLastCheck);
            
            [LoggerMessage(LogLevel.Debug, "Check not ready to run yet")]
            public static partial void CheckNotReadyToRunYet(ILogger logger);
            
            [LoggerMessage(LogLevel.Debug, "Running outstanding message check at {MessageCheckTime} after {SecondsSinceLastCheck} seconds wait")]
            public static partial void RunningOutstandingMessageCheck(ILogger logger, DateTimeOffset messageCheckTime, double secondsSinceLastCheck);
            
            [LoggerMessage(LogLevel.Information, "Sent message: Id:{Id}")]
            public static partial void SentMessage(ILogger logger, string id);

            [LoggerMessage(LogLevel.Debug, "Confirmation for Call Id:{Id} on {Topic}; it has no outbox row, skipping the mark-dispatched write")]
            public static partial void SkippedMarkDispatchedForCall(ILogger logger, string id, string topic);

            [LoggerMessage(LogLevel.Warning, "Publish confirmation failed for message Id:{Id} on topic {Topic}")]
            public static partial void ConfirmationFailed(ILogger logger, string id, string topic);

            [LoggerMessage(LogLevel.Warning, "Observability failed while handling a publish confirmation; confirmation handling continued")]
            public static partial void ConfirmationObservabilityFault(ILogger logger, Exception ex);

            [LoggerMessage(LogLevel.Warning, "Error handling publish confirmation for message Id:{Id} on topic {Topic}; message left un-dispatched for Sweeper retry")]
            public static partial void ConfirmationDispatchError(ILogger logger, string id, string topic, Exception ex);
            
            [LoggerMessage(LogLevel.Information, "Decoupled invocation of message: Topic:{Topic} Id:{Id}")]
            public static partial void DecoupledInvocationOfMessage(ILogger logger, string topic, string id);
            
            [LoggerMessage(LogLevel.Information, "Bulk Dispatching {NumberOfMessages} for Topic {TopicName}")]
            public static partial void BulkDispatchingMessages(ILogger logger, int numberOfMessages, string topicName);
            
            [LoggerMessage(LogLevel.Debug, "Begin count of outstanding messages")]
            public static partial void BeginCountOfOutstandingMessages(ILogger logger);
            
            [LoggerMessage(LogLevel.Error, "Error getting outstanding message count, reset count")]
            public static partial void ErrorGettingOutstandingMessageCount(ILogger logger, Exception ex);
            
            [LoggerMessage(LogLevel.Debug, "Current outstanding count is {OutstandingCount}")]
            public static partial void CurrentOutstandingCount(ILogger logger, int outstandingCount);
            
            [LoggerMessage(LogLevel.Error, "Outbox message {MessageId} on {Topic} cannot be encoded and remains outstanding. Correct the message or its wire mapping before retrying.")]
            public static partial void UnencodableOutboxMessage(ILogger logger, string messageId, string topic, Exception exception);

            [LoggerMessage(LogLevel.Error, "Wire encoding failed during bulk publish on {Topic}. Check outstanding rows {MessageIds} and broker confirmations before retrying.")]
            public static partial void UnencodableOutboxBatch(ILogger logger, string topic, string messageIds, Exception exception);

            [LoggerMessage(LogLevel.Error, "Exception whilst trying to publish message")]
            public static partial void ExceptionWhilstTryingToPublishMessage(ILogger logger, Exception exception);
            
            [LoggerMessage(LogLevel.Information, "Messages have been cleared")]
            public static partial void MessagesHaveBeenCleared(ILogger logger);
            
            [LoggerMessage(LogLevel.Error, "Error while dispatching from outbox")]
            public static partial void ErrorWhileDispatchingFromOutbox(ILogger logger, Exception exception);

            [LoggerMessage(LogLevel.Error, "No matching producer found for topic {Topic}; leaving its message(s) in the outbox and continuing the sweep")]
            public static partial void NoMatchingProducerForTopic(ILogger logger, string topic, Exception exception);
            
            [LoggerMessage(LogLevel.Information, "Skipping dispatch of messages as another thread is running")]
            public static partial void SkippingDispatchOfMessages(ILogger logger);

            [LoggerMessage(LogLevel.Error, "Message(s) with Id(s) {MissingIds} not found in Outbox; dispatching found messages")]
            public static partial void OutboxMessagesNotFound(ILogger logger, string missingIds);
            
            [LoggerMessage(LogLevel.Debug, "Outbox outstanding message count is: {OutstandingMessageCount}")]
            public static partial void OutboxOutstandingMessageCount(ILogger logger, int outstandingMessageCount);

            [LoggerMessage(LogLevel.Warning, "Failed to close the producer registry while disposing the mediator; continuing to dispose the mapper and transform factories")]
            public static partial void FailedToCloseProducers(ILogger logger, Exception exception);

            [LoggerMessage(LogLevel.Warning, "Failed to dispose owned resource {ResourceType} while disposing the mediator; continuing with the remaining resources")]
            public static partial void FailedToDisposeOwnedResource(ILogger logger, string resourceType, Exception exception);

            [LoggerMessage(LogLevel.Warning, "The outbox circuit breaker failed to begin a trip batch; tripping topics directly for this sweep")]
            public static partial void FailedToBeginTripBatch(ILogger logger, Exception exception);

            [LoggerMessage(LogLevel.Warning, "The outbox circuit breaker failed to write a trip batch; the sweep result is unaffected")]
            public static partial void FailedToWriteTripBatch(ILogger logger, Exception exception);

            [LoggerMessage(LogLevel.Warning, "Outbox metric recording failed; the metric has been dropped but the Outbox operation was unaffected")]
            public static partial void OutboxMetricsFault(ILogger logger, Exception ex);

            [LoggerMessage(LogLevel.Warning, "Outbox notification channel for topic '{Topic}' and type '{Type}' failed to raise notifications for a batch: {ExceptionType}")]
            public static partial void BatchRaiseFaulted(ILogger logger, RoutingKey topic, CloudEventsType type, string? exceptionType);
        }
    }
}

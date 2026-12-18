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

#endregion

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.DataModel;
using Amazon.DynamoDBv2.DocumentModel;
using Amazon.DynamoDBv2.Model;
using Paramore.Brighter.DynamoDb.V4;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Outbox.DynamoDB.V4
{
    /// <summary>
    /// Stores outgoing messages in DynamoDB.
    /// </summary>
    /// <remarks>
    /// Operations use <see cref="DynamoDbConfiguration.Timeout"/> unless a per-call timeout is supplied.
    /// A per-call value of -1 uses the configured timeout; zero disables the outbox deadline.
    /// Timeouts cancel the operation through the AWS SDK cancellation token and surface as
    /// <see cref="OperationCanceledException"/>. Caller cancellation and AWS client timeouts still apply.
    /// The deadline covers the whole operation, including batch items and query pages, but cancellation
    /// is cooperative: synchronous SDK table-metadata discovery uses the AWS client's own timeout.
    /// Adding to a transaction queues a write; the later transaction commit has its own lifetime
    /// and must be cancelled through the transaction provider.
    /// </remarks>
    public class DynamoDbOutbox :
        IAmAnOutboxSync<Message, TransactWriteItemsRequest>,
        IAmAnOutboxAsync<Message, TransactWriteItemsRequest>,
        IAmACausationTrackingOutbox,
        IAmATopicCountingOutbox
    {
        private readonly DynamoDbConfiguration _configuration;
        private readonly DynamoDBContext _context;
        private readonly IAmazonDynamoDB _client;
        private readonly LoadConfig _loadConfig;
        private readonly BatchGetConfig _batchGetConfig;
        private readonly DeleteConfig _deleteConfig;
        private readonly FromQueryConfig _fromQueryConfig;
        private readonly FromScanConfig _fromScanConfig;
        private readonly ToDocumentConfig _toDocumentConfig;
        private readonly Random _random = new Random();
        private readonly TimeProvider _timeProvider;

        private readonly ConcurrentDictionary<string, TopicQueryContext> _outstandingTopicQueryContexts;
        private readonly ConcurrentDictionary<string, TopicQueryContext> _dispatchedTopicQueryContexts;

        private AllTopicsScanContext _outstandingAllTopicsScanContext;
        private AllTopicsScanContext _dispatchedAllTopicsScanContext;

        private readonly InstrumentationOptions _instrumentationOptions;
        private const string DYNAMO_DB_NAME = "outbox";
        private const int MAX_TOPIC_AGE_DAYS = 365;

        public bool ContinueOnCapturedContext { get; set; }
        
        /// <summary>
        /// The Tracer that we want to use to capture telemetry
        /// We inject this so that we can use the same tracer as the calling application
        /// You do not need to set this property as we will set it when setting up the External Service Bus
        /// </summary>
        public IAmABrighterTracer? Tracer { private get; set; }

        /// <summary>
        ///  Initialises a new instance of the <see cref="DynamoDbOutbox"/> class.
        /// </summary>
        /// <param name="client">The DynamoDBContext</param>
        /// <param name="configuration">The DynamoDB Operation Configuration</param>
        /// <param name="timeProvider">Provides a timer that can be overwritten in teests; on null uses system timer</param>
        /// <param name="instrumentationOptions"></param>
        public DynamoDbOutbox(
            IAmazonDynamoDB client,
            DynamoDbConfiguration configuration,
            TimeProvider? timeProvider = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All)
        {
            _configuration = configuration;
            _client = client;
            _context = new DynamoDBContextBuilder().WithDynamoDBClient(() => client).Build();
            _timeProvider = timeProvider ?? TimeProvider.System;
            _loadConfig = new LoadConfig
            {
                OverrideTableName = _configuration.TableName,
                ConsistentRead = true
            };

            _deleteConfig = new DeleteConfig { OverrideTableName = _configuration.TableName, };
            _fromQueryConfig = new FromQueryConfig { OverrideTableName = _configuration.TableName };
            _fromScanConfig = new FromScanConfig { OverrideTableName = _configuration.TableName };
            _toDocumentConfig = new ToDocumentConfig { OverrideTableName = _configuration.TableName, };
            _batchGetConfig = new BatchGetConfig { OverrideTableName = _configuration.TableName };

            if (_configuration.NumberOfShards > 20)
            {
                throw new ArgumentOutOfRangeException(nameof(DynamoDbConfiguration.NumberOfShards), "Maximum number of shards is 20");
            }

            _outstandingTopicQueryContexts = new ConcurrentDictionary<string, TopicQueryContext>();
            _dispatchedTopicQueryContexts = new ConcurrentDictionary<string, TopicQueryContext>();

            _outstandingAllTopicsScanContext = new AllTopicsScanContext(_configuration.ScanConcurrency);
            _dispatchedAllTopicsScanContext = new AllTopicsScanContext(_configuration.ScanConcurrency);

            _instrumentationOptions = instrumentationOptions;
        }

        /// <inheritdoc />
        /// <summary>
        /// Adds a message to the Outbox
        /// Sync over async
        /// </summary>       
        /// <param name="message">The message to be stored</param>
        /// <param name="requestContext">What is the context of this request; used to provide Span information to the call</param>
        /// <param name="outBoxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="transactionProvider">Should we participate in a transaction</param>
        public void Add(
            Message message, 
            RequestContext? requestContext,
            int outBoxTimeout = -1, 
            IAmABoxTransactionProvider<TransactWriteItemsRequest>? transactionProvider = null
            )
        {
            AddAsync(message, requestContext, outBoxTimeout, transactionProvider).ConfigureAwait(ContinueOnCapturedContext).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Adds messages to the Outbox
        /// </summary>       
        /// <param name="messages">The messages to be stored</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="transactionProvider">Should we participate in a transaction</param>
        public void Add(
            IEnumerable<Message> messages, 
            RequestContext? requestContext,
            int outBoxTimeout = -1, 
            IAmABoxTransactionProvider<TransactWriteItemsRequest>? transactionProvider = null
            )
        {
            AddAsync(messages, requestContext, outBoxTimeout, transactionProvider)
                .ConfigureAwait(ContinueOnCapturedContext).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Adds a message to the Outbox
        /// </summary>
        /// <param name="message">The message to be stored</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="transactionProvider">Should we participate in a transaction</param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        public async Task AddAsync(
            Message message,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<TransactWriteItemsRequest>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource(outBoxTimeout);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            await AddMessageAsync(message, requestContext, transactionProvider, linkedCancellation.Token, cancellationToken);
        }

        /// <summary>
        /// Adds messages to the Outbox
        /// </summary>
        /// <param name="messages">The messages to be stored</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="transactionProvider"></param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        public async Task AddAsync(
            IEnumerable<Message> messages,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<TransactWriteItemsRequest>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource(outBoxTimeout);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            linkedCancellation.Token.ThrowIfCancellationRequested();

            foreach (var message in messages)
            {
                await AddMessageAsync(message, requestContext, transactionProvider, linkedCancellation.Token, cancellationToken);
            }
        }

        /// <summary>
        /// Delete messages from the Outbox
        /// Sync over async
        /// </summary>
        /// <param name="messageIds">The messages to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="args">Additional parameters required to search if needed</param>
        public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
        {
            DeleteAsync(messageIds, requestContext).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Delete messages from the Outbox
        /// </summary>
        /// <param name="messageIds">The messages to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="args">Additional parameters required to search if needed</param>
        /// <param name="cancellationToken">Should the operation be cancelled</param>
        public async Task DeleteAsync(
            Id[] messageIds, 
            RequestContext? requestContext,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messageIds.Select(id => id.ToString())) }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.Delete, _configuration.TableName, dbAttributes: dbAttributes),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                // Batch writes can only do 25 items at a time
                var batches = messageIds
                    .Select((id, index) => new { id, index })
                    .GroupBy(x => x.index / 25)
                    .Select(g => g.Select(x => x.id).ToList())
                    .ToList();

                foreach (var batch in batches)
                {
                    var writeRequests = batch.Select(id =>
                    new WriteRequest
                    {
                        DeleteRequest = new DeleteRequest
                        {
                            Key = new Dictionary<string, AttributeValue>
                            {
                                { "MessageId", new AttributeValue { S = id.Value } }
                            }
                        }
                    }).ToList();
                    var request = new BatchWriteItemRequest
                    {
                        RequestItems = new Dictionary<string, List<WriteRequest>>()
                        {
                            { _configuration.TableName, writeRequests }
                        }
                    };

                    var response = await _client.BatchWriteItemAsync(request, cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
                    if (response.UnprocessedItems.Any())
                    {
                        throw new NullReferenceException($"The messages with ids {string.Join(",", messageIds.Select(id => id.ToString()))} could not be found in the outbox");
                    }
                }
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Returns messages that have been successfully dispatched. Eventually consistent.
        /// Sync over async
        /// </summary>
        /// <param name="dispatchedSince">How long ago was the message dispatched?</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="pageSize">How many messages returned at once?</param>
        /// <param name="pageNumber">Which page of the dispatched messages to return?</param>
        /// <param name="outboxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="args">Used to pass through the topic we are searching for messages in. Use Key: "Topic"</param>
        /// <returns>A list of dispatched messages</returns>
        public IEnumerable<Message> DispatchedMessages(
            TimeSpan dispatchedSince, 
            RequestContext requestContext,
            int pageSize = 100, 
            int pageNumber = 1, 
            int outboxTimeout = -1,
            Dictionary<string, object>? args = null)
        {
            return DispatchedMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, outboxTimeout, args, CancellationToken.None)
                .GetAwaiter().GetResult();
        }

        /// <summary>
        /// Returns messages that have been successfully dispatched. Eventually consistent.
        /// </summary>
        /// <param name="dispatchedSince">How long ago was the message dispatched?</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="pageSize">How many messages returned at once?</param>
        /// <param name="pageNumber">Which page of the dispatched messages to return?</param>
        /// <param name="outboxTimeout">Timeout in milliseconds; -1 uses the configured timeout and zero disables the outbox deadline</param>
        /// <param name="args">Used to pass through the topic we are searching for messages in. Use Key: "Topic"</param>
        /// <param name="cancellationToken">Cancel the running operation</param>
        /// <returns>A list of dispatched messages</returns>
        /// <exception cref="ArgumentException"></exception>
        public async Task<IEnumerable<Message>> DispatchedMessagesAsync(
            TimeSpan dispatchedSince,
            RequestContext requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outboxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource(outboxTimeout);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.DispatchedMessages, _configuration.TableName),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                IEnumerable<Message> result;
                if (args == null || !args.TryGetValue("Topic", out var topicArg))
                {
                    result = await DispatchedMessagesForAllTopicsAsync(dispatchedSince, pageSize, pageNumber, cancellationToken);
                }
                else
                {
                    result = await DispatchedMessagesForTopicAsync(dispatchedSince, pageSize, pageNumber, (string)topicArg, cancellationToken);
                }

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }
        
        /// <summary>
        /// Returns messages that have been successfully dispatched. Eventually consistent. 
        /// </summary>
        /// <param name="dispatchedSince">How many hours back to look</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="pageSize">The number of results to return. Only returns this number of results</param>
        /// <param name="cancellationToken">How to cancel</param>
        /// <returns></returns>
        public Task<IEnumerable<Message>> DispatchedMessagesAsync(
            TimeSpan dispatchedSince, 
            RequestContext requestContext,
            int pageSize = 100,
            CancellationToken cancellationToken = default
            )
        {
            return DispatchedMessagesAsync(dispatchedSince, requestContext, pageSize: pageSize, pageNumber: 1, outboxTimeout: -1, args: null, cancellationToken: cancellationToken);
        }

        /// <inheritdoc/>
        public Message Get(Id messageId, RequestContext requestContext, int outBoxTimeout = -1, Dictionary<string, object>? args = null)
        {
            return GetAsync(messageId, requestContext, outBoxTimeout, args).ConfigureAwait(ContinueOnCapturedContext).GetAwaiter().GetResult();
        }

        /// <inheritdoc/>
        public async Task<Message> GetAsync(
            Id messageId,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource(outBoxTimeout);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var dbAttributes = new Dictionary<string, string>()
            {
                {"db.operation.parameter.message.id", messageId.Value}
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.Get, _configuration.TableName, dbAttributes: dbAttributes),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var messageItem = await _context.LoadAsync<MessageItem>(messageId.Value, _loadConfig, cancellationToken)
                .ConfigureAwait(ContinueOnCapturedContext);
                return messageItem?.ConvertToMessage() ?? new Message();
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, int outBoxTimeout = -1, Dictionary<string, object>? args = null)
        {
            return GetAsync(messageIds, requestContext, outBoxTimeout, args).ConfigureAwait(ContinueOnCapturedContext).GetAwaiter().GetResult();
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<Message>> GetAsync(
            IEnumerable<Id> messageIds,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource(outBoxTimeout);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var dbAttributes = new Dictionary<string, string>()
            {
                {"db.operation.parameter.message.ids", string.Join(",", messageIds.Select(x => x.ToString()))}
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.Get, _configuration.TableName, dbAttributes: dbAttributes),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var batchGet = _context.CreateBatchGet<MessageItem>(_batchGetConfig);
                foreach (var id in messageIds)
                {
                    batchGet.AddKey(id.Value);
                }

                await batchGet.ExecuteAsync(cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
                return batchGet.Results.Select(x => x.ConvertToMessage());
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Update a message to show it is dispatched
        /// </summary>
        /// <param name="id">The id of the message to update</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="dispatchedAt">When was the message dispatched, defaults to UTC now</param>
        /// <param name="args"></param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        public async Task MarkDispatchedAsync(
            Id id,
            RequestContext requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var dbAttributes = new Dictionary<string, string>()
            {
                {"db.operation.parameter.message.id", id.Value}
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.MarkDispatched, _configuration.TableName, dbAttributes: dbAttributes),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var dispatchTime = dispatchedAt ?? _timeProvider.GetUtcNow();
                var updateItemRequest = new UpdateItemRequest()
                {
                    TableName = _configuration.TableName,
                    Key = new Dictionary<string, AttributeValue>
                    {
                        { "MessageId", new AttributeValue { S = id } }
                    },
                    // Remove the outstanding created time attribute to remove it from the outstanding index
                    UpdateExpression = "SET DeliveryTime = :deliveryTime, DeliveredAt = :deliveredAt REMOVE OutstandingCreatedTime",
                    ConditionExpression = "attribute_exists(MessageId)",
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>()
                    {
                        {":deliveryTime",  new AttributeValue { N = dispatchTime.Ticks.ToString() } },
                        {":deliveredAt", new AttributeValue { S = dispatchTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") } }
                    }
                };

                await _client.UpdateItemAsync(updateItemRequest, cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            }
            catch (ConditionalCheckFailedException e)
            {
                throw new NullReferenceException($"The message with id {id.Value} could not be found in the outbox", e);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Marks a set of messages as dispatched in the Outbox
        /// </summary>
        /// <param name="ids">The ides of the messages to mark as dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="dispatchedAt">What time were the messages dispatched at? Defaults to Utc.Now</param>
        /// <param name="args">What is the topic of the message</param>
        /// <param name="cancellationToken">Cancel an ongoing operation</param>
        public async Task MarkDispatchedAsync(
            IEnumerable<Id> ids,
            RequestContext requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            foreach(var messageId in ids)
            {
                await MarkDispatchedAsync(messageId, requestContext, dispatchedAt, args, cancellationToken);
            }
        }

        /// <summary>
        /// Update a message to show it is dispatched
        /// </summary>
        /// <param name="id">The id of the message to update</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="dispatchedAt">When was the message dispatched, defaults to UTC now</param>
        /// <param name="args"></param>
        public void MarkDispatched(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null, Dictionary<string, object>? args = null)
        {
            MarkDispatchedAsync(id, requestContext, dispatchedAt, args)
                .ConfigureAwait(ContinueOnCapturedContext)
                .GetAwaiter()
                .GetResult();
        }

        /// <summary>
        /// Memoized result of the live probe for the <c>Causation</c> Global Secondary Index. Null until
        /// the first probe; a concurrent race is harmless (both observers see the same table state).
        /// Access is deliberately not synchronised: a stale-null read on a weak memory model just triggers
        /// one extra idempotent probe that resolves to the same value, so the cached answer never changes
        /// once written. (<c>volatile</c> is not applicable to a nullable value type, hence this note.)
        /// </summary>
        private bool? _causationIndexExists;

        /// <inheritdoc />
        public bool SupportsCausationTracking()
            => SupportsCausationTrackingAsync()
                .ConfigureAwait(ContinueOnCapturedContext)
                .GetAwaiter()
                .GetResult();

        /// <inheritdoc />
        public async Task<bool> SupportsCausationTrackingAsync(CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            if (_causationIndexExists is { } cached)
                return cached;

            // ReplayCausationAsync queries the Causation GSI; a table provisioned before the Replay
            // feature does not have it. Probe the live table so the capability is reported honestly
            // (AC11) rather than statically claiming support and failing at replay time.
            var describeResponse = await _client
                .DescribeTableAsync(new DescribeTableRequest { TableName = _configuration.TableName }, cancellationToken)
                .ConfigureAwait(ContinueOnCapturedContext);

            // Null-guard GlobalSecondaryIndexes: it is an empty list under the SDK default
            // (AWSConfigs.InitializeCollections = true), but an app that disables that default gets
            // null for a table with no GSIs — treat that as "index absent" rather than NRE.
            var exists = describeResponse.Table.GlobalSecondaryIndexes?
                .Any(gsi => gsi.IndexName == _configuration.CausationIndexName) ?? false;

            _causationIndexExists = exists;
            return exists;
        }

        /// <inheritdoc />
        public bool ReplayCausation(string causationId, RequestContext? requestContext, Dictionary<string, object>? args = null)
        {
            // Sync-over-async: the DynamoDB SDK is async-only, so the sync IAmACausationTrackingOutbox
            // entry point (used by the sync UseInboxHandler) must block on the async path. This matches
            // the sync-over-async convention already used throughout this class (e.g. OutstandingMessages,
            // SupportsCausationTracking). Callers on a sync pipeline carry the usual deadlock caveat.
            return ReplayCausationAsync(causationId, requestContext, args)
                .ConfigureAwait(ContinueOnCapturedContext)
                .GetAwaiter()
                .GetResult();
        }

        /// <inheritdoc />
        public async Task<bool> ReplayCausationAsync(string causationId, RequestContext? requestContext,
            Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            // Mirror the relational no-op for the "inbox migrated, outbox not yet" mixed state (AC10): a table
            // provisioned before the Replay feature has no Causation GSI, so querying that index would throw a
            // ValidationException that unwinds the handler pipeline on every duplicate. Degrade to a no-op
            // instead. SupportsCausationTrackingAsync probes and memoizes live index existence. Return false so
            // the caller does not report a successful replay for this no-op.
            if (!await SupportsCausationTrackingAsync(cancellationToken).ConfigureAwait(ContinueOnCapturedContext))
                return false;

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.Replay, _configuration.TableName),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                Dictionary<string, AttributeValue>? lastEvaluatedKey = null;
                do
                {
                    var queryRequest = new QueryRequest
                    {
                        TableName = _configuration.TableName,
                        IndexName = _configuration.CausationIndexName,
                        KeyConditionExpression = "CausationId = :causationId",
                        ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                        {
                            { ":causationId", new AttributeValue { S = causationId } }
                        },
                        ProjectionExpression = "MessageId",
                        ExclusiveStartKey = lastEvaluatedKey
                    };

                    var queryResponse = await _client.QueryAsync(queryRequest, cancellationToken)
                        .ConfigureAwait(ContinueOnCapturedContext);

                    foreach (var item in queryResponse.Items)
                    {
                        if (!item.TryGetValue("MessageId", out var messageId))
                            continue;

                        // Restore the outstanding marker (from the still-present CreatedTime) and clear the
                        // dispatched state so the sweeper resends the message.
                        var updateItemRequest = new UpdateItemRequest
                        {
                            TableName = _configuration.TableName,
                            Key = new Dictionary<string, AttributeValue>
                            {
                                { "MessageId", new AttributeValue { S = messageId.S } }
                            },
                            UpdateExpression = "SET OutstandingCreatedTime = CreatedTime REMOVE DeliveryTime, DeliveredAt",
                            ConditionExpression = "attribute_exists(MessageId)"
                        };

                        try
                        {
                            await _client.UpdateItemAsync(updateItemRequest, cancellationToken)
                                .ConfigureAwait(ContinueOnCapturedContext);
                        }
                        catch (ConditionalCheckFailedException)
                        {
                            // The Causation GSI is eventually consistent, so it can list a MessageId whose base
                            // item was swept / TTL-deleted / concurrently deleted since the index last updated.
                            // Skip the vanished item and keep re-dispatching the rest of the causation rather than
                            // let the exception unwind the pagination loop (mirrors MarkDispatchedAsync).
                        }
                    }

                    lastEvaluatedKey = queryResponse.LastEvaluatedKey is { Count: > 0 }
                        ? queryResponse.LastEvaluatedKey
                        : null;
                } while (lastEvaluatedKey != null);

                return true;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        private static string? ReadCausationId(RequestContext? requestContext)
            => requestContext?.Bag.TryGetValue(RequestContextBagNames.CausationId, out var value) == true
                ? value as string
                : null;

        /// <summary>
        /// Returns messages that have yet to be dispatched
        /// Sync over async
        /// </summary>
        /// <param name="dispatchedSince">How long ago as the message sent?</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="pageSize">How many messages to return at once?</param>
        /// <param name="pageNumber">Which page number of messages</param>
        /// <param name="trippedTopics">Collection of tripped topics</param>
        /// <param name="args"></param>
        /// <returns>A list of messages that are outstanding for dispatch</returns>
        /// <exception cref="ArgumentException">
        /// The <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/> entry of <paramref name="args"/> has more than one topic.
        /// </exception>
        public IEnumerable<Message> OutstandingMessages(
            TimeSpan dispatchedSince, 
            RequestContext? requestContext,
            int pageSize = 100, 
            int pageNumber = 1,
            IEnumerable<RoutingKey>? trippedTopics = null,
            Dictionary<string, object>? args = null)
        {
            return OutstandingMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args)
                .GetAwaiter()
                .GetResult();
        }

        /// <summary>
        /// Returns messages that have yet to be dispatched
        /// </summary>
        /// <param name="dispatchedSince">How long ago as the message sent?</param>
        /// <param name="requestContext"></param>
        /// <param name="pageSize">How many messages to return at once?</param>
        /// <param name="pageNumber">Which page number of messages</param>
        /// <param name="trippedTopics">Collection of tripped topics</param>
        /// <param name="args"></param>
        /// <param name="cancellationToken">Async Cancellation Token</param>
        /// <returns>A list of messages that are outstanding for dispatch</returns>
        /// <exception cref="ArgumentException">
        /// The <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/> entry of <paramref name="args"/> has more than one topic.
        /// </exception>
        /// <remarks>
        /// All-topic scans with tripped topics read at most one batch per segment and may return a partial or empty page.
        /// Subsequent calls continue from the saved scan position, including calls requesting page 1.
        /// </remarks>
        public async Task<IEnumerable<Message>> OutstandingMessagesAsync(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            IEnumerable<RoutingKey>? trippedTopics = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.OutStandingMessages, _configuration.TableName),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var excludedTopics = new HashSet<string>(
                    trippedTopics?.Select(topic => topic.Value) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
                var expiry = OutstandingExpiry.From(args);
                IEnumerable<Message> result;
                var topic = TopicToRead(args, expiry);
                if (topic == null && expiry.ReadsOnlyExpired)
                {
                    result = Array.Empty<Message>();
                }
                else if (topic == null)
                {
                    result = await OutstandingMessagesForAllTopicsAsync(dispatchedSince, pageSize, pageNumber, excludedTopics, expiry, cancellationToken);
                }
                else if (excludedTopics.Contains(topic))
                {
                    result = Array.Empty<Message>();
                }
                else
                {
                    result = await OutstandingMessagesForTopicAsync(dispatchedSince, pageSize, pageNumber, topic, expiry, cancellationToken);
                }

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public int GetOutstandingMessageCount(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int maxCount = 100,
            Dictionary<string, object>? args = null)
        {
            return GetOutstandingMessageCountAsync(dispatchedSince, requestContext, maxCount, args)
                .ConfigureAwait(ContinueOnCapturedContext)
                .GetAwaiter()
                .GetResult();
        }

        /// <inheritdoc/>
        public async Task<int> GetOutstandingMessageCountAsync(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int maxCount = 100,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.OutStandingMessageCount, _configuration.TableName),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var olderThan = _timeProvider.GetUtcNow() - dispatchedSince;

                // Spin off requests to scan each segment
                var tasks = new List<Task<int>>();
                for (var segmentNumber = 0; segmentNumber < _configuration.ScanConcurrency; segmentNumber++)
                {
                    tasks.Add(ScanOutstandingIndexSegmentForCount(olderThan, maxCount, segmentNumber, cancellationToken));
                }

                await Task.WhenAll(tasks);

                var totalCount = Math.Min(tasks.Sum(t => t.Result), maxCount);
                span?.AddTag("db.response.returned_rows", totalCount);
                return totalCount;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        private async Task<int> ScanOutstandingIndexSegmentForCount(DateTimeOffset olderThan,
            int maxCount,
            int segmentNumber,
            CancellationToken cancellationToken)
        {
            var segmentCount = 0;
            if (maxCount <= 0)
            {
                return segmentCount;
            }

            Dictionary<string, AttributeValue>? lastEvaluatedKey = null;
            do
            {
                var request = new ScanRequest
                {
                    TableName = _configuration.TableName,
                    IndexName = _configuration.OutstandingAllTopicsIndexName,
                    ConsistentRead = false,
                    Limit = maxCount - segmentCount,
                    ExclusiveStartKey = lastEvaluatedKey,
                    Segment = segmentNumber,
                    TotalSegments = _configuration.ScanConcurrency,
                    Select = Select.COUNT,
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        {":olderThan", new AttributeValue { N = olderThan.Ticks.ToString() } }
                    },
                    FilterExpression = "OutstandingCreatedTime <= :olderThan"
                };
                ScanResponse response = await _client.ScanAsync(request, cancellationToken);

                lastEvaluatedKey = response.LastEvaluatedKey;
                segmentCount += response.Count ?? 0;
            } while (lastEvaluatedKey != null && lastEvaluatedKey.Keys.Any() && segmentCount < maxCount);

            return segmentCount;
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyDictionary<RoutingKey, int>> GetOutstandingMessageCountsByTopicAsync(
            IReadOnlyDictionary<RoutingKey, TimeSpan> dispatchedSinceByTopic,
            RequestContext? requestContext,
            int maxCountPerTopic,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            if (dispatchedSinceByTopic is null)
                throw new ArgumentNullException(nameof(dispatchedSinceByTopic));
            if (maxCountPerTopic < 1)
                throw new ArgumentOutOfRangeException(nameof(maxCountPerTopic), maxCountPerTopic, "The ceiling per topic must be at least 1.");
            CheckRequestedTopics(dispatchedSinceByTopic);

            using var timeout = CreateTimeoutSource();
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            cancellationToken = linkedCancellation.Token;
            cancellationToken.ThrowIfCancellationRequested();

            var counts = new Dictionary<RoutingKey, int>();
            if (dispatchedSinceByTopic.Count == 0)
                return counts;

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.OutStandingMessageCount, _configuration.TableName),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var now = _timeProvider.GetUtcNow();
                var numberOfShards = Math.Max(1, _configuration.NumberOfShards);
                var lowestShard = -(numberOfShards - 1);
                foreach (var request in dispatchedSinceByTopic)
                {
                    var olderThan = now - request.Value;
                    var count = 0;
                    for (var shard = lowestShard; shard < numberOfShards && count < maxCountPerTopic; shard++)
                    {
                        count += await CountOutstandingTopicShardAsync(
                            $"{request.Key.Value}_{shard}", olderThan, maxCountPerTopic - count, cancellationToken);
                    }

                    counts.Add(request.Key, count);
                }

                span?.AddTag("db.response.returned_rows", counts.Count);
                return counts;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        private async Task<int> CountOutstandingTopicShardAsync(string topicShard,
            DateTimeOffset olderThan,
            int maxCount,
            CancellationToken cancellationToken)
        {
            var shardCount = 0;
            Dictionary<string, AttributeValue>? lastEvaluatedKey = null;
            do
            {
                var request = new QueryRequest
                {
                    TableName = _configuration.TableName,
                    IndexName = _configuration.OutstandingIndexName,
                    ConsistentRead = false,
                    Limit = maxCount - shardCount,
                    ExclusiveStartKey = lastEvaluatedKey,
                    Select = Select.COUNT,
                    KeyConditionExpression = "TopicShard = :topicShard and OutstandingCreatedTime <= :olderThan",
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        {":topicShard", new AttributeValue { S = topicShard } },
                        {":olderThan", new AttributeValue { N = olderThan.Ticks.ToString() } }
                    }
                };
                var response = await _client.QueryAsync(request, cancellationToken);

                lastEvaluatedKey = response.LastEvaluatedKey;
                shardCount += response.Count ?? 0;
            } while (lastEvaluatedKey != null && lastEvaluatedKey.Keys.Any() && shardCount < maxCount);

            return shardCount;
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

        private static string? TopicToRead(Dictionary<string, object>? args, OutstandingExpiry expiry) =>
            args != null && args.TryGetValue("Topic", out var topicArg) ? (string)topicArg : expiry.OnlyExpiredTopic;

        private async Task<IEnumerable<Message>> OutstandingMessagesForAllTopicsAsync(TimeSpan dispatchedSince, int pageSize, int pageNumber,
            HashSet<string> excludedTopics, OutstandingExpiry expiry, CancellationToken cancellationToken)
        {
            // Only allow one outstanding messages scan at a time to ensure consistency of pagination tokens
            await _outstandingAllTopicsScanContext.Lock(cancellationToken);
            try
            {
                var now = _timeProvider.GetUtcNow();
                var olderThan = now - dispatchedSince;

                // Validate that this is a query for a page we can actually retrieve
                if (pageNumber != 1 && _outstandingAllTopicsScanContext.NextPage != pageNumber)
                {
                    var nextPageNumber = _outstandingAllTopicsScanContext.NextPage;
                    var errorMessage = $"Unable to query page {pageNumber} of outstanding messages for all topics - next available page is page {nextPageNumber}";
                    throw new ArgumentOutOfRangeException(nameof(pageNumber), errorMessage);
                }

                // Spin off requests to scan each segment
                var tasks = new List<Task<(List<MessageItem> Messages, string? PaginationToken)>>();
                var segmentPageSizes = GetSegmentPageSizes(pageSize);
                for (var segmentNumber = 0; segmentNumber < _configuration.ScanConcurrency; segmentNumber++)
                {
                    tasks.Add(ScanOutstandingIndexSegmentForMessages(olderThan, segmentPageSizes[segmentNumber], pageNumber, segmentNumber, excludedTopics,
                        expiry, now, cancellationToken));
                }

                var segments = await Task.WhenAll(tasks);
                cancellationToken.ThrowIfCancellationRequested();

                // A failed segment must not advance past messages collected by the other segments.
                for (var segmentNumber = 0; segmentNumber < segments.Length; segmentNumber++)
                {
                    _outstandingAllTopicsScanContext.SetPagingToken(segmentNumber, segments[segmentNumber].PaginationToken);
                }

                // Set the next page number based on the pagination tokens for the different segments
                _outstandingAllTopicsScanContext.SetNextPage();

                var allMessages = segments.SelectMany(segment => segment.Messages);
                return allMessages
                    .OrderBy(m => m.OutstandingCreatedTime)
                    .Select(m => m.ConvertToMessage());
            }
            finally
            {
                _outstandingAllTopicsScanContext.Release();
            }
        }

        private int[] GetSegmentPageSizes(int pageSize)
        {
            if (pageSize % _configuration.ScanConcurrency == 0)
            {
                return Enumerable.Repeat(pageSize / _configuration.ScanConcurrency, _configuration.ScanConcurrency).ToArray();
            }

            var remainder = pageSize % _configuration.ScanConcurrency;
            var segmentPageSizes = Enumerable.Repeat((pageSize / _configuration.ScanConcurrency) + 1, remainder).ToList();
            segmentPageSizes.AddRange(Enumerable.Repeat(pageSize / _configuration.ScanConcurrency, _configuration.ScanConcurrency - remainder));
            return segmentPageSizes.ToArray();
        }

        private async Task<(List<MessageItem> Messages, string? PaginationToken)> ScanOutstandingIndexSegmentForMessages(
            DateTimeOffset olderThan,
            int pageSize, 
            int pageNumber, 
            int segmentNumber,
            HashSet<string> excludedTopics,
            OutstandingExpiry expiry,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            string? paginationToken = _outstandingAllTopicsScanContext.GetPagingToken(segmentNumber);
            if (pageNumber != 1 && paginationToken == null)
            {
                // It may be that this segment is done but other segments have more results
                return (new List<MessageItem>(), null);
            }
            
            var segmentMessages = new List<MessageItem>();
            do
            {
                var scanFilter = new ScanFilter();
                scanFilter.AddCondition("OutstandingCreatedTime", ScanOperator.LessThanOrEqual,
                    new List<AttributeValue>
                    {
                        new AttributeValue()
                        {
                            N = olderThan.Ticks.ToString()
                        }
                    });
                var scanConfig = new ScanOperationConfig
                {
                    IndexName = _configuration.OutstandingAllTopicsIndexName,
                    ConsistentRead = false,
                    Filter = scanFilter,
                    Select = SelectValues.AllProjectedAttributes,
                    Limit = pageSize - segmentMessages.Count,
                    PaginationToken = paginationToken,
                    Segment = segmentNumber,
                    TotalSegments = _configuration.ScanConcurrency
                };
                var scan = _context.FromScanAsync<MessageItem>(scanConfig, _fromScanConfig);

                segmentMessages.AddRange((await scan.GetNextSetAsync(cancellationToken))
                    .Where(message => !excludedTopics.Contains(message.Topic ?? string.Empty) && !expiry.Excludes(message, now)));

                paginationToken = scan.IsDone ? null : scan.PaginationToken;
                // Return a partial page instead of scanning through an unbounded tripped-topic backlog.
            } while (excludedTopics.Count == 0 && paginationToken != null && segmentMessages.Count < pageSize);

            return (segmentMessages, paginationToken);
        }

        private async Task<IEnumerable<Message>> OutstandingMessagesForTopicAsync(TimeSpan dispatchedSince, int pageSize, int pageNumber,
            string topicName, OutstandingExpiry expiry, CancellationToken cancellationToken)
        {
            var context = _outstandingTopicQueryContexts.GetOrAdd(topicName, new TopicQueryContext());

            await context.Lock(cancellationToken);
            try
            {
                var now = _timeProvider.GetUtcNow();
                var olderThan = now - dispatchedSince;

                // Validate that this is a query for a page we can actually retrieve
                if (pageNumber != 1 && context.NextPage != pageNumber)
                {
                    var nextPageNumber = context.NextPage;
                    var errorMessage = $"Unable to query page {pageNumber} of outstanding messages for topic {topicName} - next available page is page {nextPageNumber}";
                    throw new ArgumentOutOfRangeException(nameof(pageNumber), errorMessage);
                }

                if (!expiry.TryGetKeyExpression(topicName, now, olderThan, out var keyExpression, out var createdBefore))
                    return Array.Empty<Message>();

                // Query as much as possible up to the max page (batch) size
                string? paginationToken = null;
                int initialShardNumber = expiry.ReadsOnlyExpired ? -(Math.Max(1, _configuration.NumberOfShards) - 1) : 0;
                if (pageNumber != 1)
                {
                    paginationToken = context.LastEvaluatedKey;
                    initialShardNumber = context.ShardNumber;
                }

                var queryResult = await PageIndexQueryToBatchSize(topicName, 
                    createdBefore,
                    pageSize, 
                    initialShardNumber, 
                    paginationToken, 
                    _configuration.OutstandingIndexName, 
                    keyExpression,
                    cancellationToken);

                // Store the progress for this topic if there are further pages
                if (!queryResult.QueryComplete)
                {
                    context.SetPaginationState(pageNumber + 1, queryResult.ShardNumber, queryResult.PaginationToken);
                }
                else
                {
                    context.Reset();
                }

                return queryResult.Messages.Select(msg => msg.ConvertToMessage());
            }
            finally
            {
                context.Release();
            }
        }

        private Task<TransactWriteItemsRequest?> AddToTransactionWrite(MessageItem messageToStore, DynamoDbUnitOfWork dynamoDbUnitOfWork, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<TransactWriteItemsRequest?>();
            var attributes = _context.ToDocument(messageToStore, _toDocumentConfig).ToAttributeMap();
            
            cancellationToken.ThrowIfCancellationRequested();
            var transaction = dynamoDbUnitOfWork.GetTransaction();
            transaction.TransactItems.Add(new TransactWriteItem{Put = new Put{TableName = _configuration.TableName, Item = attributes}});
            tcs.SetResult(transaction);
            return tcs.Task;
        }

        private async Task<IEnumerable<Message>> DispatchedMessagesForTopicAsync(
            TimeSpan dispatchedSince,
            int pageSize,
            int pageNumber,
            string topicName,
            CancellationToken cancellationToken)
        {
            var context = _dispatchedTopicQueryContexts.GetOrAdd(topicName, new TopicQueryContext());

            await context.Lock(cancellationToken);
            try
            {
                var sinceTime = _timeProvider.GetUtcNow() - dispatchedSince;

                // Validate that this is a query for a page we can actually retrieve
                if (pageNumber != 1 && pageNumber != context.NextPage)
                {
                    var nextPageNumber = context.NextPage;
                    var errorMessage = $"Unable to query page {pageNumber} of dispatched messages for topic {topicName} - next available page is page {nextPageNumber}";
                    throw new ArgumentOutOfRangeException(nameof(pageNumber), errorMessage);
                }

                // Query as much as possible up to the max page (batch) size
                string? paginationToken = null;
                int initialShardNumber = 0;
                if (pageNumber != 1)
                {
                    paginationToken = context.LastEvaluatedKey;
                    initialShardNumber = context.ShardNumber;
                }

                var queryResult = await PageIndexQueryToBatchSize(topicName,
                    sinceTime,
                    pageSize,
                    initialShardNumber,
                    paginationToken,
                    _configuration.DeliveredIndexName,
                    new KeyTopicDeliveredTimeExpression(),
                    cancellationToken);

                // Store the progress for this topic if there are further pages
                if (!queryResult.QueryComplete)
                {
                    context.SetPaginationState(pageNumber + 1, queryResult.ShardNumber, queryResult.PaginationToken);
                }
                else
                {
                    context.Reset();
                }

                return queryResult.Messages.Select(msg => msg.ConvertToMessage());
            }
            finally
            {
                context.Release();
            }
        }

        private async Task<IEnumerable<Message>> DispatchedMessagesForAllTopicsAsync(
            TimeSpan minimumAge,
            int pageSize,
            int pageNumber,
            CancellationToken cancellationToken)
        {
            // Only allow one dispatched messages scan at a time to ensure consistency of pagination tokens
            await _dispatchedAllTopicsScanContext.Lock(cancellationToken);
            try
            {
                var dispatchedBefore = _timeProvider.GetUtcNow() - minimumAge;

                // Validate that this is a query for a page we can actually retrieve
                if (pageNumber != 1 && _dispatchedAllTopicsScanContext.NextPage != pageNumber)
                {
                    var nextPageNumber = _dispatchedAllTopicsScanContext.NextPage;
                    var errorMessage = $"Unable to query page {pageNumber} of dispatched messages for all topics - next available page is page {nextPageNumber}";
                    throw new ArgumentOutOfRangeException(nameof(pageNumber), errorMessage);
                }

                // Spin off requests to scan each segment
                var tasks = new List<Task<List<MessageItem>>>();
                var segmentPageSizes = GetSegmentPageSizes(pageSize);
                for (var segmentNumber = 0; segmentNumber < _configuration.ScanConcurrency; segmentNumber++)
                {
                    tasks.Add(ScanDispatchedIndexSegment(dispatchedBefore, segmentPageSizes[segmentNumber], pageNumber, segmentNumber, cancellationToken));
                }

                await Task.WhenAll(tasks);

                // Set the next page number based on the pagination tokens for the different segments
                _dispatchedAllTopicsScanContext.SetNextPage();

                var allMessages = tasks.SelectMany(t => t.Result);
                return allMessages
                    .OrderBy(m => m.DeliveryTime)
                    .Select(m => m.ConvertToMessage());
            }
            finally
            {
                _dispatchedAllTopicsScanContext.Release();
            }
        }

        private async Task<List<MessageItem>> ScanDispatchedIndexSegment(DateTimeOffset dispatchedBefore,
            int pageSize,
            int pageNumber,
            int segmentNumber,
            CancellationToken cancellationToken)
        {
            string? paginationToken = _dispatchedAllTopicsScanContext.GetPagingToken(segmentNumber);
            if (pageNumber != 1 && paginationToken == null)
            {
                // It may be that this segment is done but other segments have more results
                return new List<MessageItem>();
            }

            var segmentMessages = new List<MessageItem>();
            do
            {
                var scanFilter = new ScanFilter();
                scanFilter.AddCondition("DeliveryTime", ScanOperator.LessThanOrEqual,
                    new List<AttributeValue>
                    {
                        new AttributeValue()
                        {
                            N = dispatchedBefore.Ticks.ToString()
                        }
                    });
                var scanConfig = new ScanOperationConfig
                {
                    IndexName = _configuration.DeliveredAllTopicsIndexName,
                    ConsistentRead = false,
                    Filter = scanFilter,
                    Select = SelectValues.AllProjectedAttributes,
                    Limit = pageSize - segmentMessages.Count,
                    PaginationToken = paginationToken,
                    Segment = segmentNumber,
                    TotalSegments = _configuration.ScanConcurrency
                };
                var scan = _context.FromScanAsync<MessageItem>(scanConfig, _fromScanConfig);

                segmentMessages.AddRange(await scan.GetNextSetAsync(cancellationToken));

                paginationToken = scan.IsDone ? null : scan.PaginationToken;
            } while (paginationToken != null && segmentMessages.Count < pageSize);

            // If there are more results, store the context for retrieving the next page
            if (paginationToken != null)
            {
                _dispatchedAllTopicsScanContext.SetPagingToken(segmentNumber, paginationToken);
            }
            else
            {
                _dispatchedAllTopicsScanContext.SetPagingToken(segmentNumber, null);
            }

            return segmentMessages;
        }

        private async Task<IndexQueryResult> PageIndexQueryToBatchSize(
            string topicName,
            DateTimeOffset sinceTime,
            int batchSize,
            int initialShardNumber,
            string? initialPaginationToken,
            string indexName,
            TopicQueryKeyExpression keyExpression,
            CancellationToken cancellationToken)
        {
            var numShards = _configuration.NumberOfShards <= 1 ? 1 : _configuration.NumberOfShards;

            var results = new List<MessageItem>();
            var paginationToken = initialPaginationToken;
            var isDone = false;
            var shard = initialShardNumber;

            while (shard < numShards && results.Count < batchSize)
            {
                do
                {
                    var queryConfig = new QueryOperationConfig
                    {
                        IndexName = indexName,
                        KeyExpression = keyExpression.Generate(topicName, sinceTime, shard),
                        Limit = batchSize - results.Count,
                        PaginationToken = paginationToken
                    };

                    var asyncSearch = _context.FromQueryAsync<MessageItem>(queryConfig, _fromQueryConfig);
                    results.AddRange(await asyncSearch.GetNextSetAsync(cancellationToken));

                    paginationToken = asyncSearch.PaginationToken;
                    isDone = asyncSearch.IsDone;
                } while (results.Count < batchSize && !isDone);

                // Only move on to the next shard if we still have room to fill up in the batch
                if (results.Count < batchSize)
                {
                    shard++;
                }
            }

            var nextShardNumber = 0;
            var queryComplete = true;
            if (!isDone)
            {
                // We are part way through a shard
                // continue on the current shard in the next batch
                nextShardNumber = shard;
                queryComplete = false;
            }
            else if (shard < numShards)
            {
                // We are exactly at the end of a shard
                // continue on the next shard in the next batch
                nextShardNumber = shard + 1;
                queryComplete = false;
            }

            return new IndexQueryResult(results, nextShardNumber, paginationToken, queryComplete);
        }

        private async Task AddMessageAsync(Message message, RequestContext? requestContext,
            IAmABoxTransactionProvider<TransactWriteItemsRequest>? transactionProvider,
            CancellationToken cancellationToken, CancellationToken callerToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var dbAttributes = new Dictionary<string, string>()
            {
                {"db.operation.parameter.message.id", message.Id.Value}
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(DbSystem.Dynamodb, DYNAMO_DB_NAME, BoxDbOperation.Add, _configuration.TableName, dbAttributes: dbAttributes),
                requestContext?.Span,
                options: _instrumentationOptions);

            try
            {
                var shard = GetShardNumber(message.Header.PartitionKey);
                var expiresAt = GetExpirationTime();
                var messageToStore = new MessageItem(message, shard, expiresAt)
                {
                    CausationId = ReadCausationId(requestContext)
                };

                if (transactionProvider != null)
                {
                    await AddToTransactionWrite(messageToStore, (DynamoDbUnitOfWork)transactionProvider, cancellationToken);
                }
                else
                {
                    await WriteMessageToOutbox(cancellationToken, messageToStore);
                }
            }
            catch (Exception ex)
            {
                Tracer?.RecordException(span, ex, callerToken);
                throw;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        private async Task WriteMessageToOutbox(CancellationToken cancellationToken, MessageItem messageToStore)
        {
            var request = new PutItemRequest
            {
                TableName = _configuration.TableName,
                Item = _context.ToDocument(messageToStore, _toDocumentConfig).ToAttributeMap(),
                ConditionExpression = "attribute_not_exists(MessageId)"
            };
            try
            {
                await _client.PutItemAsync(request, cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            }
            catch (ConditionalCheckFailedException)
            {
                // A duplicate Add keeps the original payload and its dispatch state.
            }
        }

        private CancellationTokenSource CreateTimeoutSource(int outBoxTimeout = -1)
        {
            if (outBoxTimeout < -1)
                throw new ArgumentOutOfRangeException(nameof(outBoxTimeout));

            var timeout = outBoxTimeout == -1 ? _configuration.Timeout : outBoxTimeout;
            return _timeProvider.CreateCancellationTokenSource(timeout <= 0
                ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(timeout));
        }

        private int GetShardNumber(string? partitionKey)
        {
            if (_configuration.NumberOfShards <= 1)
                return 0;

            if (partitionKey != null)
            {
                var keyBytes = Encoding.UTF8.GetBytes(partitionKey);
                var sha256 = SHA256.Create();
                var hash = sha256.ComputeHash(keyBytes);
                return BitConverter.ToInt32(hash, 0) % _configuration.NumberOfShards;
            }

            //The range is inclusive of 0 but exclusive of NumberOfShards i.e. 0, 4 produces values in range 0-3
            return _random.Next(0, _configuration.NumberOfShards);
        }

        private long? GetExpirationTime()
        {
            if (_configuration.TimeToLive.HasValue)
            {
                return _timeProvider.GetUtcNow().Add(_configuration.TimeToLive.Value).ToUnixTimeSeconds();
            }

            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter
{
    public abstract partial class RelationDatabaseOutbox(
        DbSystem dbSystem,
        IAmARelationalDatabaseConfiguration configuration,
        IAmARelationalDbConnectionProvider connectionProvider,
        IRelationDatabaseOutboxQueries queries,
        ILogger logger,
        InstrumentationOptions instrumentationOptions = InstrumentationOptions.All)
        : IAmAnOutboxSync<Message, DbTransaction>, IAmAnOutboxAsync<Message, DbTransaction>, IAmACausationTrackingOutbox
    {

        /// <summary>
        /// Gets the database configuration used by this outbox.
        /// </summary>
        /// <value>The configuration instance supplied when the outbox was constructed.</value>
        public IAmARelationalDatabaseConfiguration DatabaseConfiguration { get; } = configuration;

        private readonly int _outstandingCountTimeoutSeconds = RelationalDatabaseConfiguration.ToOutstandingCountTimeoutSeconds(
            configuration.OutstandingCountTimeout, nameof(configuration));

        private const int MAX_TOPIC_AGE_DAYS = 365;

        protected IAmARelationalDbConnectionProvider ConnectionProvider { get; } = connectionProvider;

        protected IRelationDatabaseOutboxQueries Queries => queries;

        // Non-null only when the backend's query set supports causation tracking; gates the IAmACausationTrackingOutbox behaviour.
        private IRelationalDatabaseOutboxCausationQueries? CausationQueries => queries as IRelationalDatabaseOutboxCausationQueries;

        // Lazily-probed, memoized result of whether the live table actually has the CausationId column.
        // The driver capability (CausationQueries) is static and always present once a backend implements
        // the interface, so it must NOT gate the write — an un-migrated table lacks the column and a
        // causation-aware INSERT would fail (AC10). Populated by the first probe on either the sync or
        // async path and read by both; concurrent first probes are harmless (idempotent, same result).
        // Access is deliberately not synchronised: a stale-null read on a weak memory model just triggers
        // one extra idempotent probe, and both probes resolve to the same value, so the cached answer never
        // changes once written. (`volatile` is not applicable to a nullable value type, hence this note.)
        // Never invalidated: a store constructed before provisioning caches "absent", so a mid-process
        // migration requires a restart.
        private bool? _causationColumnExists;

        private IRelationalDatabaseOutboxDataRefQueries? DataRefQueries => queries as IRelationalDatabaseOutboxDataRefQueries;
        private bool? _dataRefColumnExists;
        private bool IncludeDataRef => _dataRefColumnExists == true;

        /// <summary>
        ///     If false we the default thread synchronization context to run any continuation, if true we re-use the original
        ///     synchronization context.
        ///     Default to false unless you know that you need true, as you risk deadlocks with the originating thread if you Wait
        ///     or access the Result or otherwise block. You may need the originating synchronization context if you need to access
        ///     thread specific storage such as HTTPContext
        /// </summary>
        public bool ContinueOnCapturedContext { get; set; }

        /// <summary>
        /// The Tracer that we want to use to capture telemetry
        /// We inject this so that we can use the same tracer as the calling application
        /// You do not need to set this property as we will set it when setting up the External Service Bus
        /// </summary>
        public IAmABrighterTracer? Tracer { private get; set; }

        /// <summary>
        ///     Adds the specified message.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="outBoxTimeout"></param>
        /// <param name="transactionProvider">Connection Provider to use for this call</param>
        /// <returns>Task.</returns>
        public void Add(
            Message message,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider = null)
        {
            var dbAttributes = new Dictionary<string, string>
            {
                { "db.operation.parameter.message.id", message.Id.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.AddCommand) },
                { "db.query.text", queries.AddCommand }
            };
            
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Add, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var includeDataRef = DataRefColumnExists();
                var parameters = InitAddDbParameters(message);
                var includeCausation = CausationColumnExists();
                if (includeCausation)
                {
                    parameters = [.. parameters, CreateSqlParameter("@CausationId", DbType.String, ReadCausationId(requestContext))];
                }

                WriteToStore(transactionProvider, connection => InitAddDbCommand(connection, parameters, includeDataRef, includeCausation), () =>
                {
                    logger.LogWarning(
                        "MsSqlOutbox: A duplicate Message with the MessageId {Id} was inserted into the Outbox, ignoring and continuing",
                        message.Id);
                });
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Adds the specified message.
        /// </summary>
        /// <param name="messages">The message.</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="transactionProvider">Connection Provider to use for this call</param>
        /// <returns>Task.</returns>
        public void Add(
            IEnumerable<Message> messages,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider = null
        )
        {
            var dbAttributes = new Dictionary<string, string>
            {
                { "db.operation.parameter.message.ids", string.Join(",", messages.Select(m => m.Id)) },
                { "db.operation.name", ExtractSqlOperationName(queries.BulkAddCommand) },
                { "db.query.text", queries.BulkAddCommand }
            };
            
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Add, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var includeDataRef = DataRefColumnExists();
                var includeCausation = CausationColumnExists();
                var causationId = includeCausation ? ReadCausationId(requestContext) : null;

                WriteToStore(transactionProvider,
                    connection => InitBulkAddDbCommand(messages.ToList(), connection, includeDataRef, includeCausation, causationId),
                    () => logger.LogWarning("Outbox: At least one message already exists in the outbox"));
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Adds the specified message to the outbox 
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="transactionProvider">Connection Provider to use for this call</param>
        /// <param name="cancellationToken">Cancellation Token</param>
        /// <returns>Task&lt;Message&gt;.</returns>
        public async Task AddAsync(
            Message message,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>
            {
                { "db.operation.parameter.message.id", message.Id.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.AddCommand) },
                { "db.query.text", queries.AddCommand }
            };

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Add, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var includeDataRef = await DataRefColumnExistsAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                var parameters = InitAddDbParameters(message);
                var includeCausation = await CausationColumnExistsAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                if (includeCausation)
                {
                    parameters = [.. parameters, CreateSqlParameter("@CausationId", DbType.String, ReadCausationId(requestContext))];
                }

                await WriteToStoreAsync(transactionProvider,
                    connection => InitAddDbCommand(connection, parameters, includeDataRef, includeCausation), () =>
                    {
                        logger.LogWarning(
                            "A duplicate Message with the MessageId {Id} was inserted into the Outbox, ignoring and continuing",
                            message.Id);
                    },
                    cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            }
            catch (Exception ex)
            {
                Tracer?.RecordException(span, ex, cancellationToken);
                throw;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Awaitable add the specified message.
        /// </summary>
        /// <param name="messages">The message.</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="outBoxTimeout">The time allowed for the write in milliseconds; on a -1 default</param>
        /// <param name="transactionProvider">The Connection Provider to use for this call</param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        /// <returns><see cref="Task"/>.</returns>
        public async Task AddAsync(
            IEnumerable<Message> messages,
            RequestContext? requestContext,
            int outBoxTimeout = -1,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messages.Select(m => m.Id.Value)) },
                { "db.operation.name", ExtractSqlOperationName(queries.BulkAddCommand) },
                { "db.query.text", queries.BulkAddCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Add, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var includeDataRef = await DataRefColumnExistsAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                var includeCausation = await CausationColumnExistsAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                var causationId = includeCausation ? ReadCausationId(requestContext) : null;

                await WriteToStoreAsync(transactionProvider,
                    connection => InitBulkAddDbCommand(messages.ToList(), connection, includeDataRef, includeCausation, causationId),
                    () => logger.LogWarning("MsSqlOutbox: At least one message already exists in the outbox"),
                    cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            }
            catch (Exception ex)
            {
                Tracer?.RecordException(span, ex, cancellationToken);
                throw;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Delete the specified messages
        /// </summary>
        /// <param name="messageIds">The id of the message to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="args">Additional parameters required for search, if any</param>
        public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messageIds.Select(id => id.Value)) },
                { "db.operation.name", ExtractSqlOperationName(queries.DeleteMessagesCommand) },
                { "db.query.text", queries.DeleteMessagesCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Delete, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                if (messageIds.Any())
                    WriteToStore(null,
                        connection => InitDeleteDispatchedCommand(connection, messageIds.Select(m => m.ToString())),
                        null);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Delete the specified messages
        /// </summary>
        /// <param name="messageIds">The id of the message to delete</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">The Cancellation Token</param>
        public Task DeleteAsync(
            Id[] messageIds,
            RequestContext? requestContext,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messageIds.Select(id => id.Value)) },
                { "db.operation.name", ExtractSqlOperationName(queries.DeleteMessagesCommand) },
                { "db.query.text", queries.DeleteMessagesCommand },
            };

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Delete, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                if (!messageIds.Any())
                    return Task.CompletedTask;

                return WriteToStoreAsync(null,
                    connection => InitDeleteDispatchedCommand(connection, messageIds.Select(m => m.ToString())), null,
                    cancellationToken);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Retrieves messages that have been sent within the window
        /// </summary>
        /// <param name="dispatchedSince">How long ago would the message have been dispatched.</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="pageSize">How many messages in a page</param>
        /// <param name="pageNumber">Which page of messages to get</param>
        /// <param name="outboxTimeout"></param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">The Cancellation Token</param>
        /// <returns>A list of dispatched messages</returns>
        /// <remarks>
        /// A row that cannot be read is logged and skipped, and the page is filled from the rows after it. The next page
        /// can then repeat some of the messages in this one.
        /// </remarks>
        public async Task<IEnumerable<Message>> DispatchedMessagesAsync(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outboxTimeout = 0,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.PagedDispatchedCommand) },
                { "db.query.text", queries.PagedDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.DispatchedMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = await ReadReadablePageAsync(
                    (connection, page) =>
                        CreatePagedDispatchedCommand(connection, dispatchedSince, pageSize, page, outboxTimeout),
                    pageSize, pageNumber, cancellationToken);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Get the messages that have been dispatched
        /// </summary>
        /// <param name="hoursDispatchedSince">The number of hours since the message was dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="pageSize">The amount to return</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">The Cancellation Token</param>
        /// <returns>Messages that have already been dispatched</returns>
        public Task<IEnumerable<Message>> DispatchedMessagesAsync(
            int hoursDispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            return DispatchedMessagesAsync(TimeSpan.FromHours(hoursDispatchedSince),
                requestContext,
                pageSize,
                args: args, cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Retrieves messages that have been sent within the window
        /// </summary>
        /// <param name="dispatchedSince">How long ago would the message have been dispatched in milliseconds</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="pageSize">How many messages in a page</param>
        /// <param name="pageNumber">Which page of messages to get</param>
        /// <param name="outBoxTimeout"></param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>A list of dispatched messages</returns>
        /// <remarks>
        /// A row that cannot be read is logged and skipped, and the page is filled from the rows after it. The next page
        /// can then repeat some of the messages in this one.
        /// </remarks>
        public IEnumerable<Message> DispatchedMessages(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outBoxTimeout = 0,
            Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.PagedDispatchedCommand) },
                { "db.query.text", queries.PagedDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.DispatchedMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = ReadReadablePage(
                    (connection, page) =>
                        CreatePagedDispatchedCommand(connection, dispatchedSince, pageSize, page, outBoxTimeout),
                    pageSize, pageNumber);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Retrieves messages that have been sent within the window
        /// </summary>
        /// <param name="hoursDispatchedSince">The number of hours since the message was dispatched</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="pageSize">How many messages in a page</param>
        /// <param name="pageNumber">Which page of messages to get</param>
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>A list of dispatched messages</returns>
        /// <remarks>
        /// A row that cannot be read is logged and skipped, and the page is filled from the rows after it. The next page
        /// can then repeat some of the messages in this one.
        /// </remarks>
        public IEnumerable<Message> DispatchedMessages(
            int hoursDispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            int outBoxTimeout = 0,
            Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.PagedDispatchedCommand) },
                { "db.query.text", queries.PagedDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.DispatchedMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = ReadReadablePage(
                    (connection, page) =>
                        CreatePagedDispatchedCommand(connection, TimeSpan.FromHours(hoursDispatchedSince), pageSize,
                            page, outBoxTimeout),
                    pageSize, pageNumber);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Gets the specified message
        /// </summary>
        /// <param name="messageIds">The Ids of the messages</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <returns>The message</returns>
        public IEnumerable<Message> Get(
            IEnumerable<Id> messageIds,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messageIds) },
                { "db.operation.name", ExtractSqlOperationName(queries.GetMessagesCommand) },
                { "db.query.text", queries.GetMessagesCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = ReadFromStore(
                    connection => InitGetMessagesCommand(connection, messageIds.Select(m => m.ToString()).ToList(),
                        outBoxTimeout),
                    MapListFunction);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Gets the specified message
        /// </summary>
        /// <param name="messageId">The id of the message to get</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>        
        /// <param name="outBoxTimeout">How long to wait for the message before timing out</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <returns>The message</returns>
        public Message Get(
            Id messageId,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null
        )
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.id", messageId.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.GetMessageCommand) },
                { "db.query.text", queries.GetMessageCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var message = ReadFromStore(connection => InitGetMessageCommand(connection, messageId, outBoxTimeout),
                    MapFunction);

                return message;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// get as an asynchronous operation.
        /// </summary>
        /// <param name="messageId">The message identifier.</param>
        /// <param name="requestContext"></param>
        /// <param name="outBoxTimeout">The time allowed for the read in milliseconds; on  a -2 default</param>
        /// <param name="args">For outboxes that require additional parameters such as topic, provide an optional arg</param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        /// <returns><see cref="Task{Message}" />.</returns>
        public async Task<Message> GetAsync(
            Id messageId,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.id", messageId.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.GetMessageCommand) },
                { "db.query.text", queries.GetMessageCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var message = await ReadFromStoreAsync(
                    connection => InitGetMessageCommand(connection, messageId, outBoxTimeout),
                    dr => MapFunctionAsync(dr, cancellationToken), cancellationToken);

                return message;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<Message>> GetAsync(
            IEnumerable<Id> messageIds,
            RequestContext requestContext,
            int outBoxTimeout = -1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default
        )
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", messageIds.Select(id => id.Value)) },
                { "db.operation.name", ExtractSqlOperationName(queries.GetMessagesCommand) },
                { "db.query.text", queries.GetMessagesCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = await ReadFromStoreAsync(
                    connection =>
                        InitGetMessagesCommand(connection, messageIds.Select(m => m.Value).ToList(), outBoxTimeout),
                    async (dr) => await MapListFunctionAsync(dr, cancellationToken), cancellationToken);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Returns all messages in the store
        /// </summary>
        /// <param name="pageSize">Number of messages to return in search results (default = 100)</param>
        /// <param name="pageNumber">Page number of results to return (default = 1)</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>A list of messages</returns>
        public IList<Message> Get(RequestContext? requestContext, int pageSize = 100, int pageNumber = 1,
            Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.PagedReadCommand) },
                { "db.query.text", queries.PagedReadCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = ReadFromStore(connection => CreatePagedReadCommand(connection, pageSize, pageNumber),
                    MapListFunction).ToList();

                span?.AddTag("db.response.returned_rows", result.Count);
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Returns all messages in the store
        /// </summary>
        /// <param name="requestContext">The context from the request pipeline</param>
        /// <param name="pageSize">Number of messages to return in search results (default = 100)</param>
        /// <param name="pageNumber">Page number of results to return (default = 1)</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">Cancellation Token</param>
        /// <returns></returns>
        public async Task<IList<Message>> GetAsync(
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.PagedReadCommand) },
                { "db.query.text", queries.PagedReadCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = (await ReadFromStoreAsync(
                    connection => CreatePagedReadCommand(connection, pageSize, pageNumber),
                    dr => MapListFunctionAsync(dr, cancellationToken), cancellationToken)).ToList();

                span?.AddTag("db.response.returned_rows", result.Count);
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Get the number of messages in the Outbox that are not dispatched
        /// </summary>
        /// <param name="cancellationToken">Cancel the async operation</param>
        /// <returns></returns>
        public async Task<int> GetNumberOfOutstandingMessagesAsync(RequestContext? requestContext,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.GetNumberOfOutstandingMessagesCommand) },
                { "db.query.text", queries.GetNumberOfOutstandingMessagesCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                return await ReadFromStoreAsync(CreateRemainingOutstandingCommand,
                    dr => MapOutstandingCountAsync(dr, cancellationToken), cancellationToken);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Get the number of messages in the Outbox that are not dispatched
        /// </summary>
        /// <returns></returns>
        public int GetNumberOfOutstandingMessages(RequestContext? requestContext)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(queries.GetNumberOfOutstandingMessagesCommand) },
                { "db.query.text", queries.GetNumberOfOutstandingMessagesCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Get, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                return ReadFromStore(CreateRemainingOutstandingCommand, MapOutstandingCount);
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
        /// <param name="args">Allows additional arguments for specific Outbox Db providers</param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        public async Task MarkDispatchedAsync(
            Id id,
            RequestContext? requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.id", id.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.MarkDispatchedCommand) },
                { "db.query.text", queries.MarkDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.MarkDispatched, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                await WriteToStoreAsync(null,
                    connection => InitMarkDispatchedCommand(connection, id, dispatchedAt ?? DateTimeOffset.UtcNow),
                    null,
                    cancellationToken);
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <summary>
        /// Update messages to show it is dispatched
        /// </summary>
        /// <param name="ids">The ids of the messages to update</param>
        /// <param name="requestContext">What is the context for this request; used to access the Span</param>
        /// <param name="dispatchedAt">When was the message dispatched, defaults to UTC now</param>
        /// <param name="args">Allows additional arguments to be passed for specific Db providers</param>
        /// <param name="cancellationToken">Allows the sender to cancel the request pipeline. Optional</param>
        public async Task MarkDispatchedAsync(
            IEnumerable<Id> ids,
            RequestContext? requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.ids", string.Join(",", ids.Select(m => m.Value)) },
                { "db.operation.name", ExtractSqlOperationName(queries.MarkMultipleDispatchedCommand) },
                { "db.query.text", queries.MarkMultipleDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.MarkDispatched, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                await WriteToStoreAsync(null,
                    connection => InitMarkDispatchedCommand(connection, ids, dispatchedAt ?? DateTimeOffset.UtcNow),
                    null,
                    cancellationToken);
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
        /// <param name="args">Allows additional arguments to be provided for specific Outbox Db providers</param>
        public void MarkDispatched(
            Id id,
            RequestContext requestContext,
            DateTimeOffset? dispatchedAt = null,
            Dictionary<string, object>? args = null)
        {
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.parameter.message.id", id.Value },
                { "db.operation.name", ExtractSqlOperationName(queries.MarkDispatchedCommand) },
                { "db.query.text", queries.MarkDispatchedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.MarkDispatched, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                WriteToStore(null,
                    connection => InitMarkDispatchedCommand(connection, id, dispatchedAt ?? DateTime.UtcNow),
                    null);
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
        /// <param name="pageSize">The number of entries on a page</param>
        /// <param name="pageNumber">The page to return</param>
        /// <param name="trippedTopics">Collection of tripped topics</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <returns>Outstanding Messages</returns>
        /// <remarks>
        /// A row that cannot be read is logged and skipped, and the page is filled from the rows after it. The next page
        /// can then repeat some of the messages in this one.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// <paramref name="args"/> carries <see cref="OutboxMaxAges.ExcludeExpiredArgsKey"/> or
        /// <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/>, and the outbox queries do not implement
        /// <see cref="IRelationalDatabaseOutboxExpiryQueries"/>.
        /// </exception>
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
            var expiryBounds = ReadExpiryBounds(args);
            if (expiryBounds.GiveAnEmptyPage)
                return [];

            return ReadOutstandingMessages(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, -1, expiryBounds);
        }

        private IEnumerable<Message> ReadOutstandingMessages(TimeSpan dispatchedSince, RequestContext? requestContext, int pageSize, int pageNumber, IEnumerable<RoutingKey>? trippedTopics, int commandTimeout, ExpiryBounds expiryBounds)
        {
            var pagedCommand = PagedCommandFor(expiryBounds);
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(pagedCommand) },
                { "db.query.text", pagedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.OutStandingMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = ReadReadablePage(
                    (connection, page) => CreatePagedOutstandingCommand(connection, dispatchedSince, pageSize, page, trippedTopics ?? [], commandTimeout, expiryBounds),
                    pageSize, pageNumber);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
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
        /// <param name="pageSize">The number of entries to return in a page</param>
        /// <param name="pageNumber">The page number to return</param>
        /// <param name="trippedTopics">Collection of tripped topics</param>
        /// <param name="args">Additional parameters required for search, if any</param>
        /// <param name="cancellationToken">Async Cancellation Token</param>
        /// <returns>Outstanding Messages</returns>
        /// <remarks>
        /// A row that cannot be read is logged and skipped, and the page is filled from the rows after it. The next page
        /// can then repeat some of the messages in this one.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// <paramref name="args"/> carries <see cref="OutboxMaxAges.ExcludeExpiredArgsKey"/> or
        /// <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/>, and the outbox queries do not implement
        /// <see cref="IRelationalDatabaseOutboxExpiryQueries"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// The <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/> entry of <paramref name="args"/> has more than one topic.
        /// </exception>
        public async Task<IEnumerable<Message>> OutstandingMessagesAsync(
            TimeSpan dispatchedSince,
            RequestContext? requestContext,
            int pageSize = 100,
            int pageNumber = 1,
            IEnumerable<RoutingKey>? trippedTopics = null,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default)
        {
            var expiryBounds = ReadExpiryBounds(args);
            if (expiryBounds.GiveAnEmptyPage)
                return [];

            return await ReadOutstandingMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, -1, expiryBounds, cancellationToken);
        }

        private async Task<IEnumerable<Message>> ReadOutstandingMessagesAsync(TimeSpan dispatchedSince, RequestContext? requestContext, int pageSize, int pageNumber, IEnumerable<RoutingKey>? trippedTopics, int commandTimeout, ExpiryBounds expiryBounds, CancellationToken cancellationToken)
        {
            var pagedCommand = PagedCommandFor(expiryBounds);
            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(pagedCommand) },
                { "db.query.text", pagedCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.OutStandingMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var result = await ReadReadablePageAsync(
                    (connection, page) => CreatePagedOutstandingCommand(connection, dispatchedSince, pageSize, page, trippedTopics ?? [], commandTimeout, expiryBounds),
                    pageSize, pageNumber, cancellationToken);

                span?.AddTag("db.response.returned_rows", result.Count());
                return result;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public int GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext? requestContext, int maxCount = 100, Dictionary<string, object>? args = null)
        {
            if (queries is not IRelationalDatabaseOutboxCountQueries countQueries)
                return ReadOutstandingMessages(dispatchedSince, requestContext, maxCount, 1, null, _outstandingCountTimeoutSeconds, ExpiryBounds.None).Count();

            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(countQueries.GetOutstandingMessageCountCommand) },
                { "db.query.text", countQueries.GetOutstandingMessageCountCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.OutStandingMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var count = ReadFromStore(
                    connection => CreateOutstandingCountCommand(connection, countQueries, dispatchedSince, maxCount),
                    MapOutstandingCount);
                span?.AddTag("db.response.returned_rows", 1);
                return count;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc/>
        public async Task<int> GetOutstandingMessageCountAsync(TimeSpan dispatchedSince, RequestContext? requestContext, int maxCount = 100, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        {
            if (queries is not IRelationalDatabaseOutboxCountQueries countQueries)
                return (await ReadOutstandingMessagesAsync(dispatchedSince, requestContext, maxCount, 1, null, _outstandingCountTimeoutSeconds, ExpiryBounds.None, cancellationToken)).Count();

            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(countQueries.GetOutstandingMessageCountCommand) },
                { "db.query.text", countQueries.GetOutstandingMessageCountCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.OutStandingMessages, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var count = await ReadFromStoreAsync(
                    connection => CreateOutstandingCountCommand(connection, countQueries, dispatchedSince, maxCount),
                    dr => MapOutstandingCountAsync(dr, cancellationToken), cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                span?.AddTag("db.response.returned_rows", 1);
                return count;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc cref="IAmATopicCountingOutbox.GetOutstandingMessageCountsByTopicAsync"/>
        /// <exception cref="NotSupportedException">
        /// The outbox queries do not implement <see cref="IRelationalDatabaseOutboxTopicCountQueries"/>.
        /// </exception>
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
            cancellationToken.ThrowIfCancellationRequested();

            if (queries is not IRelationalDatabaseOutboxTopicCountQueries topicCountQueries)
                throw new NotSupportedException(
                    $"The outbox queries do not implement {nameof(IRelationalDatabaseOutboxTopicCountQueries)}.");

            var dbAttributes = new Dictionary<string, string>()
            {
                { "db.operation.name", ExtractSqlOperationName(topicCountQueries.GetOutstandingMessageCountByTopicCommand) },
                { "db.query.text", topicCountQueries.GetOutstandingMessageCountByTopicCommand }
            };
            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.OutStandingMessageCount, DatabaseConfiguration.OutBoxTableName,
                    dbAttributes: dbAttributes),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                var counts = new Dictionary<RoutingKey, int>();
                foreach (var request in dispatchedSinceByTopic)
                {
                    var count = await ReadFromStoreAsync(
                        connection => CreateOutstandingCountByTopicCommand(connection, topicCountQueries, request.Key, request.Value, maxCountPerTopic),
                        dr => MapOutstandingCountAsync(dr, cancellationToken), cancellationToken)
                        .ConfigureAwait(ContinueOnCapturedContext);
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

        /// <inheritdoc />
        public bool SupportsCausationTracking() => CausationColumnExists();

        /// <inheritdoc />
        public Task<bool> SupportsCausationTrackingAsync(CancellationToken cancellationToken = default)
            => CausationColumnExistsAsync(cancellationToken);

        // Schema support is cached for this outbox instance; recreate it after migrating the table.
        private bool DataRefColumnExists()
        {
            if (DataRefQueries is null)
                return false;

            return _dataRefColumnExists ??= ReadFromStore(
                connection => CreateCommand(connection, GenerateSqlText(DataRefQueries.DataRefColumnExistsCommand), -1),
                MapBoolFunction);
        }

        private async Task<bool> DataRefColumnExistsAsync(CancellationToken cancellationToken)
        {
            if (DataRefQueries is null)
                return false;

            if (_dataRefColumnExists is { } cached)
                return cached;

            var exists = await ReadFromStoreAsync(
                connection => CreateCommand(connection, GenerateSqlText(DataRefQueries.DataRefColumnExistsCommand), -1),
                dr => MapBoolFunctionAsync(dr, cancellationToken),
                cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            _dataRefColumnExists = exists;
            return exists;
        }

        private string AddCommand(bool includeDataRef, bool includeCausation)
        {
            if (includeDataRef)
                return includeCausation ? DataRefQueries!.AddDataRefCausationCommand : DataRefQueries!.AddDataRefCommand;

            return includeCausation ? CausationQueries!.AddCausationCommand : queries.AddCommand;
        }

        private string BulkAddCommand(bool includeDataRef, bool includeCausation)
        {
            if (includeDataRef)
                return includeCausation ? DataRefQueries!.BulkAddDataRefCausationCommand : DataRefQueries!.BulkAddDataRefCommand;

            return includeCausation ? CausationQueries!.BulkAddCausationCommand : queries.BulkAddCommand;
        }

        // Memoized live-schema probe shared by SupportsCausationTracking[Async] and the Add gate.
        private bool CausationColumnExists()
        {
            if (CausationQueries is null)
            {
                return false;
            }

            return _causationColumnExists ??= ReadFromStore(
                connection => CreateCommand(connection, GenerateSqlText(CausationQueries.CausationColumnExistsCommand), -1),
                MapBoolFunction);
        }

        private async Task<bool> CausationColumnExistsAsync(CancellationToken cancellationToken)
        {
            if (CausationQueries is null)
            {
                return false;
            }

            if (_causationColumnExists is { } cached)
            {
                return cached;
            }

            var exists = await ReadFromStoreAsync(
                connection => CreateCommand(connection, GenerateSqlText(CausationQueries.CausationColumnExistsCommand), -1),
                dr => MapBoolFunctionAsync(dr, cancellationToken),
                cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
            _causationColumnExists = exists;
            return exists;
        }

        /// <inheritdoc />
        public bool ReplayCausation(string causationId, RequestContext? requestContext,
            Dictionary<string, object>? args = null)
        {
            // Gate on the live schema probe, not just the static query interface: every backend implements
            // IRelationalDatabaseOutboxCausationQueries even when its table is un-migrated. In the mixed
            // state (inbox migrated, outbox not) the handler still hands us a real causation id, so we must
            // no-op here rather than UPDATE ... WHERE CausationId = @id against the absent column (AC10).
            // Return false so the caller does not report a successful replay for this no-op.
            if (CausationQueries is null || !CausationColumnExists())
            {
                return false;
            }

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Replay, DatabaseConfiguration.OutBoxTableName),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                WriteToStore(null, connection => InitReplayCausationCommand(connection, causationId), null);
                return true;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        /// <inheritdoc />
        public async Task<bool> ReplayCausationAsync(string causationId, RequestContext? requestContext,
            Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        {
            // Gate on the live schema probe, not just the static query interface: every backend implements
            // IRelationalDatabaseOutboxCausationQueries even when its table is un-migrated. In the mixed
            // state (inbox migrated, outbox not) the handler still hands us a real causation id, so we must
            // no-op here rather than UPDATE ... WHERE CausationId = @id against the absent column (AC10).
            // Return false so the caller does not report a successful replay for this no-op.
            if (CausationQueries is null
                || !await CausationColumnExistsAsync(cancellationToken).ConfigureAwait(ContinueOnCapturedContext))
            {
                return false;
            }

            var span = Tracer?.CreateDbSpan(
                new BoxSpanInfo(dbSystem, DatabaseConfiguration.DatabaseName, BoxDbOperation.Replay, DatabaseConfiguration.OutBoxTableName),
                requestContext?.Span,
                options: instrumentationOptions);

            try
            {
                await WriteToStoreAsync(null, connection => InitReplayCausationCommand(connection, causationId), null,
                    cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
                return true;
            }
            finally
            {
                Tracer?.EndSpan(span);
            }
        }

        protected virtual void WriteToStore(
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider,
            Func<DbConnection, DbCommand> commandFunc,
            Action? loggingAction
        )
        {
            var connection = GetOpenConnection(ConnectionProvider, transactionProvider);

            using var command = commandFunc.Invoke(connection);
            try
            {
                if (transactionProvider is { HasOpenTransaction: true })
                {
                    command.Transaction = transactionProvider.GetTransaction();
                }

                command.ExecuteNonQuery();
            }
            catch (Exception exception)
            {
                if (!IsExceptionUniqueOrDuplicateIssue(exception))
                {
                    throw;
                }

                loggingAction?.Invoke();
                Log.DuplicateDetectedInBatch(logger);
            }
            finally
            {
                FinishWrite(connection, transactionProvider);
            }
        }

        protected virtual async Task WriteToStoreAsync(
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider,
            Func<DbConnection, DbCommand> commandFunc,
            Action? loggingAction,
            CancellationToken cancellationToken
        )
        {
            var connection = await GetOpenConnectionAsync(ConnectionProvider, transactionProvider, cancellationToken)
                .ConfigureAwait(ContinueOnCapturedContext);

#if NETSTANDARD
            using var command = commandFunc.Invoke(connection);
#else
            await using var command = commandFunc.Invoke(connection);
#endif

            try
            {
                if (transactionProvider is { HasOpenTransaction: true })
                {
                    command.Transaction = await transactionProvider.GetTransactionAsync(cancellationToken)
                        .ConfigureAwait(ContinueOnCapturedContext);
                }

                await command
                    .ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
            }
            catch (Exception exception)
            {
                if (!IsExceptionUniqueOrDuplicateIssue(exception))
                {
                    throw;
                }
                
                loggingAction?.Invoke();
            }
            finally
            {
                FinishWrite(connection, transactionProvider);
            }
        }

        protected abstract bool IsExceptionUniqueOrDuplicateIssue(Exception ex);

        protected virtual T ReadFromStore<T>(
            Func<DbConnection, DbCommand> commandFunc,
            Func<DbDataReader, T> resultFunc
        )
        {
            var connection = GetOpenConnection(ConnectionProvider, null);
            using var command = commandFunc.Invoke(connection);
            try
            {
                return resultFunc.Invoke(command.ExecuteReader());
            }
            finally
            {
                connection.Close();
            }
        }

        protected virtual async Task<T> ReadFromStoreAsync<T>(
            Func<DbConnection, DbCommand> commandFunc,
            Func<DbDataReader, Task<T>> resultFunc,
            CancellationToken cancellationToken
        )
        {
            var connection = await GetOpenConnectionAsync(ConnectionProvider, null, cancellationToken)
                .ConfigureAwait(ContinueOnCapturedContext);
            
#if NETSTANDARD
            using var command = commandFunc.Invoke(connection);
#else
            await using var command = commandFunc.Invoke(connection);
#endif
            try
            {
                var dr = await command.ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext);
                
                return await resultFunc.Invoke(dr)
                    .ConfigureAwait(ContinueOnCapturedContext);
            }
            finally
            {
#if NETSTANDARD
                connection.Close();
#else
                await connection
                    .CloseAsync()
                    .ConfigureAwait(ContinueOnCapturedContext);
#endif
            }
        }

        protected virtual DbConnection GetOpenConnection(IAmARelationalDbConnectionProvider defaultConnectionProvider,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider)
        {
            var connectionProvider = defaultConnectionProvider;
            if (transactionProvider is IAmARelationalDbConnectionProvider transConnectionProvider)
                connectionProvider = transConnectionProvider;

            var connection = connectionProvider.GetConnection();

            if (connection.State != ConnectionState.Open)
                connection.Open();

            return connection;
        }

        protected virtual void FinishWrite(DbConnection connection,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider)
        {
            if (transactionProvider != null)
                transactionProvider.Close();
            else
                connection.Close();
        }

        protected virtual async Task<DbConnection> GetOpenConnectionAsync(
            IAmARelationalDbConnectionProvider defaultConnectionProvider,
            IAmABoxTransactionProvider<DbTransaction>? transactionProvider, CancellationToken cancellationToken)
        {
            var connectionProvider = defaultConnectionProvider;
            if (transactionProvider is IAmARelationalDbConnectionProvider transConnectionProvider)
                connectionProvider = transConnectionProvider;

            var connection = await connectionProvider.GetConnectionAsync(cancellationToken);

            if (connection.State != ConnectionState.Open)
                await connection.OpenAsync(cancellationToken);

            return connection;
        }

        private DbCommand CreatePagedDispatchedCommand(
            DbConnection connection,
            TimeSpan timeDispatchedSince,
            int pageSize,
            int pageNumber,
            int outboxTimeout)
            => CreateCommand(connection, GenerateSqlText(queries.PagedDispatchedCommand), outboxTimeout,
                CreatePagedDispatchedParameters(timeDispatchedSince, pageSize, pageNumber));

        private DbCommand CreatePagedReadCommand(
            DbConnection connection,
            int pageSize,
            int pageNumber
        )
            => CreateCommand(connection, GenerateSqlText(queries.PagedReadCommand), 0,
                CreatePagedReadParameters(pageSize, pageNumber));

        private DbCommand CreatePagedOutstandingCommand(
            DbConnection connection,
            TimeSpan timeSinceAdded,
            int pageSize,
            int pageNumber,
            IEnumerable<RoutingKey> trippedTopics,
            int outboxTimeout,
            ExpiryBounds expiryBounds)
        {
            var inClause = GeneratePagedOutstandingCommandInStatementAndAddParameters(trippedTopics.ToList());
            var expiryClause = GenerateExpiryClauseAndAddParameters(expiryBounds);

            return CreateCommand(connection, GenerateSqlText(PagedCommandFor(expiryBounds), inClause.inClause + expiryClause.clause), outboxTimeout,
                CreatePagedOutstandingParameters(timeSinceAdded, pageSize, pageNumber, inClause.parameters.Concat(expiryClause.parameters).ToArray()));
        }

        private string PagedCommandFor(ExpiryBounds expiryBounds) =>
            expiryBounds.OnlyExpired is null ? queries.PagedOutstandingCommand : expiryBounds.Queries!.PagedExpiredCommand;

        private (string inClause, IDbDataParameter[] parameters) GeneratePagedOutstandingCommandInStatementAndAddParameters(
            IEnumerable<RoutingKey> topics)
        {
            var topicsList = topics.Select(x => x.Value).ToList();
            var inClause = GenerateInClauseAndAddParameters(topicsList);
            
            var inClauseSql = topicsList.Count > 0
                ? string.Format(queries.PagedOutstandingCommandInStatement, inClause.inClause)
                : string.Empty;

            return (inClauseSql, inClause.parameters);
        }

        private ExpiryBounds ReadExpiryBounds(Dictionary<string, object>? args)
        {
            if (args is null || !CarriesAnExpiryKey(args))
                return ExpiryBounds.None;

            if (queries is not IRelationalDatabaseOutboxExpiryQueries expiryQueries)
                throw new NotSupportedException(
                    $"The outbox queries do not implement {nameof(IRelationalDatabaseOutboxExpiryQueries)}.");

            var onlyExpired = MaxAgesUnder(OutboxMaxAges.OnlyExpiredArgsKey, args);
            if (onlyExpired?.ByTopic.Count > 1)
                throw new ArgumentException($"The {OutboxMaxAges.OnlyExpiredArgsKey} entry accepts only one topic.", nameof(args));

            return new ExpiryBounds(expiryQueries, MaxAgesUnder(OutboxMaxAges.ExcludeExpiredArgsKey, args), onlyExpired, DateTimeOffset.UtcNow);
        }

        private static bool CarriesAnExpiryKey(Dictionary<string, object> args) =>
            args.ContainsKey(OutboxMaxAges.ExcludeExpiredArgsKey) || args.ContainsKey(OutboxMaxAges.OnlyExpiredArgsKey);

        private static OutboxMaxAges? MaxAgesUnder(string argsKey, Dictionary<string, object> args) =>
            args.TryGetValue(argsKey, out var maxAges) ? maxAges as OutboxMaxAges : null;

        private (string clause, IDbDataParameter[] parameters) GenerateExpiryClauseAndAddParameters(ExpiryBounds expiryBounds)
        {
            var parameters = new List<IDbDataParameter>();
            var excluded = GenerateExpiredMessagePredicate(expiryBounds, expiryBounds.Excluded, "Excluded", parameters);
            var onlyExpired = GenerateExpiredMessagePredicate(expiryBounds, expiryBounds.OnlyExpired, "OnlyExpired", parameters);

            var clause = (excluded.Length > 0 ? $" AND NOT ({excluded})" : string.Empty)
                + (onlyExpired.Length > 0 ? $" AND ({onlyExpired})" : string.Empty);
            return (clause, parameters.ToArray());
        }

        private string GenerateExpiredMessagePredicate(ExpiryBounds expiryBounds, OutboxMaxAges? maxAges, string parameterPrefix,
            List<IDbDataParameter> parameters)
        {
            if (maxAges is null)
                return string.Empty;

            var fragments = new List<string>();
            foreach (var maxAge in maxAges.ByTopic.Where(maxAge => !expiryBounds.PutsCutoffBeforeTheEarliestTimestamp(maxAge.Value)))
            {
                var topicParameter = $"@{parameterPrefix}Topic{fragments.Count}";
                var cutoffParameter = $"@{parameterPrefix}Cutoff{fragments.Count}";
                parameters.Add(CreateSqlParameter(topicParameter, DbType.String, maxAge.Key.Value));
                parameters.Add(CreateSqlParameter(cutoffParameter, DbType.DateTimeOffset, expiryBounds.Now - maxAge.Value));
                fragments.Add(string.Format(expiryBounds.Queries!.ExpiredMessageFragment, topicParameter, cutoffParameter));
            }

            return string.Join(" OR ", fragments);
        }

        private readonly record struct ExpiryBounds(
            IRelationalDatabaseOutboxExpiryQueries? Queries,
            OutboxMaxAges? Excluded,
            OutboxMaxAges? OnlyExpired,
            DateTimeOffset Now)
        {
            public static ExpiryBounds None => default;

            public bool GiveAnEmptyPage =>
                OnlyExpired is not null
                && (OnlyExpired.ByTopic.Count == 0 || OnlyExpired.ByTopic.Values.Any(PutsCutoffBeforeTheEarliestTimestamp));

            public bool PutsCutoffBeforeTheEarliestTimestamp(TimeSpan maxAge) => maxAge > Now - Queries!.EarliestTimestamp;
        }

        private DbCommand CreateOutstandingCountCommand(DbConnection connection,
            IRelationalDatabaseOutboxCountQueries countQueries, TimeSpan dispatchedSince, int maxCount)
            => CreateCommand(connection, GenerateSqlText(countQueries.GetOutstandingMessageCountCommand),
                _outstandingCountTimeoutSeconds, CreatePagedOutstandingParameters(dispatchedSince, maxCount, 1, []));

        private DbCommand CreateOutstandingCountByTopicCommand(DbConnection connection,
            IRelationalDatabaseOutboxTopicCountQueries topicCountQueries, RoutingKey topic, TimeSpan dispatchedSince, int maxCount)
            => CreateCommand(connection, GenerateSqlText(topicCountQueries.GetOutstandingMessageCountByTopicCommand),
                _outstandingCountTimeoutSeconds,
                CreatePagedOutstandingParameters(dispatchedSince, maxCount, 1, [CreateSqlParameter("@Topic", DbType.String, topic.Value)]));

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

        private DbCommand CreateRemainingOutstandingCommand(DbConnection connection)
            => CreateCommand(connection, GenerateSqlText(queries.GetNumberOfOutstandingMessagesCommand), 0);

        private DbCommand InitAddDbCommand(
            DbConnection connection,
            IDbDataParameter[] parameters,
            bool includeDataRef,
            bool includeCausation
        )
            => CreateCommand(connection,
                GenerateSqlText(AddCommand(includeDataRef, includeCausation)),
                0, parameters);

        private DbCommand InitReplayCausationCommand(DbConnection connection, string causationId)
            => CreateCommand(connection, GenerateSqlText(CausationQueries!.ReplayCausationCommand), 0,
                CreateSqlParameter("@CausationId", DbType.String, causationId));

        private DbCommand InitBulkAddDbCommand(List<Message> messages, DbConnection connection, bool includeDataRef,
            bool includeCausation, string? causationId)
        {
            var insertClause = GenerateBulkInsert(messages, includeCausation, causationId);
            var addCommand = BulkAddCommand(includeDataRef, includeCausation);
            return CreateCommand(connection, GenerateSqlText(addCommand, insertClause.insertClause), 0,
                insertClause.parameters);
        }

        protected virtual DbCommand InitMarkDispatchedCommand(DbConnection connection, Id messageId, DateTimeOffset? dispatchedAt)
            => CreateCommand(connection, GenerateSqlText(queries.MarkDispatchedCommand), 0,
                CreateSqlParameter("MessageId", messageId.Value),
                CreateSqlParameter("DispatchedAt", dispatchedAt?.ToUniversalTime()));

        private DbCommand InitMarkDispatchedCommand(DbConnection connection, IEnumerable<Id> messageIds,
            DateTimeOffset? dispatchedAt)
        {
            var inClause = GenerateInClauseAndAddParameters(messageIds.Select(m => m.ToString()).ToList());
            return CreateCommand(connection, GenerateSqlText(queries.MarkMultipleDispatchedCommand, inClause.inClause),
                0,
                inClause.parameters.Append(CreateSqlParameter("DispatchedAt", dispatchedAt?.ToUniversalTime()))
                    .ToArray());
        }

        private DbCommand InitGetMessageCommand(DbConnection connection, Id messageId, int outBoxTimeout = -1)
            => CreateCommand(connection, GenerateSqlText(queries.GetMessageCommand), outBoxTimeout,
                CreateSqlParameter("MessageId", messageId.Value));

        private DbCommand InitGetMessagesCommand(DbConnection connection, List<string> messageIds,
            int outBoxTimeout = -1)
        {
            var inClause = GenerateInClauseAndAddParameters(messageIds);
            return CreateCommand(connection, GenerateSqlText(queries.GetMessagesCommand, inClause.inClause),
                outBoxTimeout,
                inClause.parameters);
        }

        protected virtual string GenerateSqlText(string sqlFormat, params string[] orderedParams)
            => string.Format(sqlFormat, orderedParams.Prepend(DatabaseConfiguration.OutBoxTableName).ToArray());

        private DbCommand InitDeleteDispatchedCommand(DbConnection connection, IEnumerable<string> messageIds)
        {
            var inClause = GenerateInClauseAndAddParameters(messageIds.ToList());
            return CreateCommand(connection, GenerateSqlText(queries.DeleteMessagesCommand, inClause.inClause), 0,
                inClause.parameters);
        }

        protected virtual DbCommand CreateCommand(DbConnection connection, string sqlText, int outBoxTimeout,
            params IDbDataParameter[] parameters)
        {
            var command = connection.CreateCommand();

            command.CommandTimeout = outBoxTimeout < 0 ? 0 : outBoxTimeout;
            command.CommandText = sqlText;
            command.Parameters.AddRange(parameters);

            return command;
        }


        protected virtual IDbDataParameter[] CreatePagedOutstandingParameters(TimeSpan since, int pageSize,
            int pageNumber, IDbDataParameter[] inParams)
        {
            var parameters = new IDbDataParameter[3];
            parameters[0] = CreateSqlParameter("@Skip", Math.Max(pageNumber - 1, 0) * pageSize);
            parameters[1] = CreateSqlParameter("@Take", pageSize);
            parameters[2] = CreateSqlParameter("@TimestampSince", DateTimeOffset.UtcNow.Subtract(since));

            return parameters.Concat(inParams).ToArray();
        }

        protected virtual IDbDataParameter[] CreatePagedDispatchedParameters(TimeSpan dispatchedSince, int pageSize, int pageNumber)
        {
            var parameters = new IDbDataParameter[3];
            parameters[0] = CreateSqlParameter("@Skip", Math.Max(pageNumber - 1, 0) * pageSize);
            parameters[1] = CreateSqlParameter("@Take", pageSize);
            parameters[2] = CreateSqlParameter("@DispatchedSince", DateTimeOffset.UtcNow.Subtract(dispatchedSince));

            return parameters;
        }

        protected virtual IDbDataParameter[] CreatePagedReadParameters(int pageSize, int pageNumber)
        {
            var parameters = new IDbDataParameter[2];
            parameters[0] = CreateSqlParameter("@Skip", Math.Max(pageNumber - 1, 0) * pageSize);
            parameters[1] = CreateSqlParameter("@Take", pageSize);

            return parameters;
        }

        protected abstract IDbDataParameter CreateSqlParameter(string parameterName, object? value);
        protected abstract IDbDataParameter CreateSqlParameter(string parameterName, DbType dbType, object? value);

        protected virtual IDbDataParameter[] InitAddDbParameters(Message message, int? position = null)
        {
            var prefix = position.HasValue ? $"p{position}_" : "";
            var bagJson = JsonSerializer.Serialize(message.Header.Bag, JsonSerialisationOptions.Options);
            
            var body = DatabaseConfiguration.BinaryMessagePayload ? 
                CreateSqlParameter($"@{prefix}Body", DbType.Binary, message.Body.ToByteArray())
                : CreateSqlParameter($"@{prefix}Body", DbType.String, message.Body.Value);

            IDbDataParameter[] parameters =
            [
                body,
                CreateSqlParameter($"@{prefix}MessageId", DbType.String, message.Id.Value),
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
                CreateSqlParameter($"@{prefix}MessageType", DbType.String, message.Header.MessageType.ToString()),
#pragma warning restore CS0618
                CreateSqlParameter($"@{prefix}Topic", DbType.String, message.Header.Topic.Value),
                CreateSqlParameter($"@{prefix}Timestamp", DbType.DateTimeOffset, message.Header.TimeStamp.ToUniversalTime()),
                CreateSqlParameter($"@{prefix}CorrelationId", DbType.String, message.Header.CorrelationId.Value),
                CreateSqlParameter($"@{prefix}ReplyTo", DbType.String, message.Header.ReplyTo?.Value),
                CreateSqlParameter($"@{prefix}ContentType", DbType.String, message.Header.ContentType.ToString()),
                CreateSqlParameter($"@{prefix}PartitionKey", DbType.String, message.Header.PartitionKey.Value),
                CreateSqlParameter($"@{prefix}HeaderBag", DbType.String, bagJson),
                CreateSqlParameter($"@{prefix}Source", DbType.String, message.Header.Source.ToString()),
                CreateSqlParameter($"@{prefix}Type", DbType.String, message.Header.Type.Value),
                CreateSqlParameter($"@{prefix}DataSchema", DbType.String, message.Header.DataSchema?.ToString()),
                CreateSqlParameter($"@{prefix}Subject", DbType.String, message.Header.Subject),
                CreateSqlParameter($"@{prefix}TraceParent", DbType.String, message.Header.TraceParent?.Value),
                CreateSqlParameter($"@{prefix}TraceState", DbType.String, message.Header.TraceState?.Value),
                CreateSqlParameter($"@{prefix}Baggage", DbType.String, message.Header.Baggage.ToString()),
                CreateSqlParameter($"@{prefix}WorkflowId", DbType.String, message.Header.WorkflowId?.Value),
                CreateSqlParameter($"@{prefix}JobId", DbType.String, message.Header.JobId?.Value),
            ];

            return IncludeDataRef
                ? [.. parameters, CreateSqlParameter($"@{prefix}DataRef", DbType.String, message.Header.DataRef)]
                : parameters;
        }

        protected virtual Message MapFunction(DbDataReader dr)
        {
            return dr.Read() ? MapAMessage(dr) : new Message();
        }

        protected virtual async Task<Message> MapFunctionAsync(DbDataReader dr, CancellationToken cancellationToken)
        {
            if (await dr.ReadAsync(cancellationToken)
                    .ConfigureAwait(ContinueOnCapturedContext))
            {
                return MapAMessage(dr);
            }

            return new Message();}

        // Unreadable rows take up places in a page, so a page that has any is filled from the rows after it. Otherwise
        // enough of them would hide every readable message behind them.
        private IEnumerable<Message> ReadReadablePage(
            Func<DbConnection, int, DbCommand> createPageCommand, int pageSize, int pageNumber)
        {
            var rows = ReadRows(pageNumber);
            var messages = rows.ToList();
            while (HasRoomForMoreRows(messages, rows, pageSize))
            {
                rows = ReadRows(++pageNumber);
                FillPage(messages, rows, pageSize);
            }

            return messages;

            IEnumerable<Message> ReadRows(int page) =>
                ReadFromStore(connection => createPageCommand(connection, page), MapListFunction);
        }

        private async Task<IEnumerable<Message>> ReadReadablePageAsync(
            Func<DbConnection, int, DbCommand> createPageCommand, int pageSize, int pageNumber, CancellationToken cancellationToken)
        {
            var rows = await ReadRowsAsync(pageNumber).ConfigureAwait(ContinueOnCapturedContext);
            var messages = rows.ToList();
            while (HasRoomForMoreRows(messages, rows, pageSize))
            {
                rows = await ReadRowsAsync(++pageNumber).ConfigureAwait(ContinueOnCapturedContext);
                FillPage(messages, rows, pageSize);
            }

            return messages;

            Task<IEnumerable<Message>> ReadRowsAsync(int page) =>
                ReadFromStoreAsync(connection => createPageCommand(connection, page),
                    dr => MapListFunctionAsync(dr, cancellationToken), cancellationToken);
        }

        private static bool HasRoomForMoreRows(List<Message> messages, IEnumerable<Message> lastRows, int pageSize) =>
            messages.Count < pageSize && lastRows is MappedRows rows && rows.Count + rows.UnreadableCount == pageSize;

        // A message that arrives between two reads moves the rows along, so a row can be read twice.
        private static void FillPage(List<Message> messages, IEnumerable<Message> rows, int pageSize)
        {
            var alreadyInPage = new HashSet<Id>(messages.Select(message => message.Id));
            messages.AddRange(rows.Where(row => !alreadyInPage.Contains(row.Id)).Take(pageSize - messages.Count));
        }

        protected virtual IEnumerable<Message> MapListFunction(DbDataReader dr)
        {
            var messages = new MappedRows();
            try
            {
                while (dr.Read())
                {
                    try
                    {
                        messages.Add(MapAMessage(dr));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.FailedToMapOutboxMessage(logger, ex, TryGetMessageIdForLogging(dr), DatabaseConfiguration.OutBoxTableName);
                        messages.UnreadableCount++;
                    }
                }
            }
            finally
            {
                dr.Close();
            }

            return messages;
        }

        protected virtual async Task<IEnumerable<Message>> MapListFunctionAsync(DbDataReader dr,
            CancellationToken cancellationToken)
        {
            var messages = new MappedRows();
            try
            {
                while (await dr.ReadAsync(cancellationToken).ConfigureAwait(ContinueOnCapturedContext))
                {
                    try
                    {
                        messages.Add(MapAMessage(dr));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.FailedToMapOutboxMessage(logger, ex, TryGetMessageIdForLogging(dr), DatabaseConfiguration.OutBoxTableName);
                        messages.UnreadableCount++;
                    }
                }
            }
            finally
            {
#if NETSTANDARD2_0
                dr.Close();
#else
                await dr.CloseAsync().ConfigureAwait(ContinueOnCapturedContext);
#endif
            }

            return messages;
        }

        private string TryGetMessageIdForLogging(DbDataReader dr)
        {
            try
            {
                if (TryGetOrdinal(dr, MessageIdColumnName, out var ordinal) && !dr.IsDBNull(ordinal))
                    return dr.GetString(ordinal);
            }
            catch
            {
                // Ignore secondary failures while extracting diagnostic context from an unreadable row.
            }

            return "<unknown>";
        }

        protected virtual int MapOutstandingCount(DbDataReader dr)
        {
            int outstandingMessages = -1;
            if (dr.Read())
            {
                outstandingMessages = dr.GetInt32(0);
            }

            dr.Close();
            return outstandingMessages;
        }
        
        protected virtual async Task<int> MapOutstandingCountAsync(DbDataReader dr, CancellationToken cancellationToken)
        {
            int outstandingMessages = -1;
            if (await dr.ReadAsync(cancellationToken).ConfigureAwait(ContinueOnCapturedContext))
            {
                outstandingMessages = dr.GetInt32(0);
            }

#if NETSTANDARD2_0
            dr.Close();
#else
            await dr.CloseAsync().ConfigureAwait(ContinueOnCapturedContext);
#endif

            return outstandingMessages;
        }

        // Returns true when the probe query returns at least one row (the CausationId column exists).
        protected virtual bool MapBoolFunction(DbDataReader dr)
        {
            try
            {
                return dr.HasRows;
            }
            finally
            {
                dr.Close();
            }
        }

#if NETSTANDARD
        // Async counterpart of MapBoolFunction.
        protected virtual Task<bool> MapBoolFunctionAsync(DbDataReader dr, CancellationToken cancellationToken)
        {
            try
            {
                return Task.FromResult(dr.HasRows);
            }
            finally
            {
                dr.Close();
            }
        }
#else
        // Async counterpart of MapBoolFunction.
        protected virtual async Task<bool> MapBoolFunctionAsync(DbDataReader dr, CancellationToken cancellationToken)
        {
            try
            {
                return dr.HasRows;
            }
            finally
            {
                await dr.CloseAsync().ConfigureAwait(ContinueOnCapturedContext);
            }
        }
#endif

        // Reads the causation id from the request context bag, if present.
        private static string? ReadCausationId(RequestContext? requestContext)
            => requestContext?.Bag.TryGetValue(RequestContextBagNames.CausationId, out var value) == true
                ? value as string
                : null;

        protected virtual (string inClause, IDbDataParameter[] parameters) GenerateInClauseAndAddParameters(
            List<string> messageIds)
        {
            var paramNames = messageIds.Select((_, i) => "@p" + i).ToArray();

            var parameters = new IDbDataParameter[messageIds.Count];
            for (int i = 0; i < paramNames.Length; i++)
            {
                parameters[i] = CreateSqlParameter(paramNames[i], DbType.String, messageIds[i]);
            }

            return (string.Join(",", paramNames), parameters);
        }

        protected virtual (string insertClause, IDbDataParameter[] parameters) GenerateBulkInsert(
            List<Message> messages, bool includeCausation = false, string? causationId = null)
        {
            var messageParams = new List<string>();
            var parameters = new List<IDbDataParameter>();

            for (int i = 0; i < messages.Count; i++)
            {
                // include all columns in the same order as the CREATE TABLE DDL:
                var rowColumns =
                    $"(@p{i}_MessageId, @p{i}_MessageType, @p{i}_Topic, @p{i}_Timestamp, @p{i}_CorrelationId, " +
                    $"@p{i}_ReplyTo, @p{i}_ContentType, @p{i}_PartitionKey, @p{i}_HeaderBag, @p{i}_Body, " +
                    $"@p{i}_Source, @p{i}_Type, @p{i}_DataSchema, @p{i}_Subject, @p{i}_TraceParent, @p{i}_TraceState, " +
                    $"@p{i}_Baggage, @p{i}_WorkflowId, @p{i}_JobId";

                if (IncludeDataRef)
                    rowColumns += $", @p{i}_DataRef";

                // The bulk causation insert appends a trailing CausationId column; bind one per-row parameter so each
                // batched message carries the same causation id as the single Add path would.
                rowColumns += includeCausation ? $", @p{i}_CausationId)" : ")";
                messageParams.Add(rowColumns);

                parameters.AddRange(InitAddDbParameters(messages[i], i));
                if (includeCausation)
                {
                    parameters.Add(CreateSqlParameter($"@p{i}_CausationId", DbType.String, causationId));
                }
            }

            return (string.Join(",", messageParams), parameters.ToArray());
        }

        private static string ExtractSqlOperationName(string queryText)
        {
            return queryText.Split(' ')[0];
        }
        
        protected virtual Message MapAMessage(DbDataReader dr)
        {
            var header = new MessageHeader(
                messageId:  GetMessageId(dr),
                topic: GetTopic(dr),
                messageType: GetMessageType(dr),
                source: GetSource(dr),
                type: GetEventType(dr),
                timeStamp: GetTimeStamp(dr),
                correlationId: GetCorrelationId(dr),
                replyTo:  GetReplyTo(dr),
                contentType: GetContentType(dr),
                partitionKey: GetPartitionKey(dr),
                dataSchema: GetDataSchema(dr),
                subject: GetSubject(dr),
                handledCount: 0, // HandledCount is zero when restored from the Outbox
                workflowId: GetWorkflowId(dr),
                jobId: GetJobId(dr),
                delayed: TimeSpan.Zero, // Delayed is zero when restored from the Outbox
                traceParent: GetTraceParent(dr),
                traceState:  GetTraceState(dr),
                baggage:  GetBaggage(dr)
            )
            {
                SpecVersion = GetSpecVersion(dr), 
                DataRef = GetDataRef(dr)
            };
            
            Dictionary<string, object>? dictionaryBag = GetContextBag(dr);
            if (dictionaryBag != null)
            {
                foreach (var keyValue in dictionaryBag)
                {
                    header.Bag.Add(keyValue.Key, keyValue.Value);
                }
            }

            var body = DatabaseConfiguration.BinaryMessagePayload
                ? new MessageBody(GetBodyAsByteArray(dr))
                : new MessageBody(GetBodyAsString(dr));

            return new Message(header, body);
        }
        
        protected virtual bool TryGetOrdinal(DbDataReader dr, string columnName, out int ordinal)
        {
            try
            {
                ordinal = dr.GetOrdinal(columnName);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                ordinal = -1;
                return false;
            }
            catch (IndexOutOfRangeException)
            {
                // SpecVersion column does not exist, return -1 and true to indicate error
                ordinal = -1;
                return false;
            }
        }

        protected virtual string BodyColumnName => "Body";
        protected virtual byte[] GetBodyAsByteArray(DbDataReader dr)
        {
            var body = dr.GetStream(dr.GetOrdinal(BodyColumnName));
            if (body is MemoryStream memoryStream) // No need to dispose a MemoryStream, I do not think they dare to ever change that
            {
                return memoryStream.ToArray(); // Then we can just return its value, instead of copying manually
            }

            var ms = new MemoryStream();
            body.CopyTo(ms);
            body.Dispose();
            return ms.ToArray();
        }

        protected virtual string GetBodyAsString(DbDataReader dr) => dr.GetString(dr.GetOrdinal(BodyColumnName));
        

        protected virtual string BaggageColumnName => "Baggage";
        protected virtual Baggage GetBaggage(DbDataReader dr)
        {
            var baggage = new Baggage();
            if (!TryGetOrdinal(dr, BaggageColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return baggage;
            }

            var baggageString = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(baggageString))
            {
                return baggage;
            }
           
            baggage.LoadBaggage(baggageString);
            return baggage;
        }

        protected virtual string ContentTypeColumnName => "ContentType";
        protected virtual ContentType GetContentType(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, ContentTypeColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return new ContentType(MediaTypeNames.Text.Plain);
            }
            
            var contentType = dr.GetString(ordinal);
            return string.IsNullOrEmpty(contentType) ? new ContentType(MediaTypeNames.Text.Plain) : new ContentType(contentType);
        }

        protected virtual string HeaderBagColumnName => "HeaderBag";
        protected virtual Dictionary<string, object>? GetContextBag(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, HeaderBagColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return new Dictionary<string, object>();
            }

            var headerBag = dr.GetString(ordinal);
            var dictionaryBag = JsonSerializer.Deserialize<Dictionary<string, object>>(headerBag, JsonSerialisationOptions.Options);
            return dictionaryBag;
        }

        protected virtual string CorrelationIdColumnName => "CorrelationId";
        protected virtual Id GetCorrelationId(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, CorrelationIdColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return Id.Empty;
            }
            
            var correlationId = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(correlationId))
            {
                return Id.Empty;
            }
            
            return new Id(correlationId);
        }
        
        protected virtual string DataRefColumnName => "DataRef";
        protected virtual string? GetDataRef(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, DataRefColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            
            return dr.GetString(ordinal);
        }
        
        protected virtual string PartitionKeyColumnName => "PartitionKey";
        protected virtual PartitionKey GetPartitionKey(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, PartitionKeyColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return string.Empty;
            }
            
            var partitionKey = dr.GetString(ordinal);
            return string.IsNullOrEmpty(partitionKey) ? PartitionKey.Empty : new PartitionKey(partitionKey);
        }
        
        protected virtual string DataSchemaColumnName => "DataSchema";
        protected virtual Uri? GetDataSchema(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, DataSchemaColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }

            // CloudEvents defines dataschema as a URI-reference, which may be relative
            return Uri.TryCreate(dr.GetString(ordinal), UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
        }
        
        protected virtual string TypeColumnName => "Type";
        protected virtual CloudEventsType GetEventType(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, TypeColumnName, out var ordinal) || dr.IsDBNull(ordinal))
                return CloudEventsType.Empty;
            
            var type = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(type))
                return CloudEventsType.Empty;

            return new CloudEventsType(type);
        }
        
        protected virtual string JobIdColumnName => "JobId";

        protected virtual Id? GetJobId(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, JobIdColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            var jobId = dr.GetString(ordinal);
            return string.IsNullOrEmpty(jobId) ? null : new Id(jobId);
        }

        protected virtual string TopicColumnName => "Topic";
        protected virtual RoutingKey GetTopic(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, TopicColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return RoutingKey.Empty;
            }
            
            var topic = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(topic))
            {
                return RoutingKey.Empty;
            }
            
            return new RoutingKey(topic);
        }
        
        protected virtual string ReplyToColumnName => "ReplyTo";
        protected virtual RoutingKey? GetReplyTo(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, ReplyToColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            
            var topic = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(topic))
            {
                return null;
            }
            
            return new RoutingKey(topic);
        }
        
        protected virtual string MessageTypeColumnName => "MessageType";
        protected virtual MessageType GetMessageType(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, MessageTypeColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return MessageType.MT_NONE;
            }

            var value = dr.GetString(ordinal);
            if (string.IsNullOrEmpty(value))
            {
                return MessageType.MT_NONE;
            }
            
#if NETSTANDARD
            return (MessageType)Enum.Parse(typeof(MessageType), value);
#else
            return Enum.Parse<MessageType>(value);
#endif
        }
        
        protected virtual string MessageIdColumnName => "MessageId";
        protected virtual Id GetMessageId(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, MessageIdColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return Id.Random();
            }
 
            var id = dr.GetString(ordinal);
            return new Id(id);
        }
        
        protected virtual string SourceColumnName => "Source";
        protected virtual Uri GetSource(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, SourceColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return new Uri(MessageHeader.DefaultSource);
            }

            return Uri.TryCreate(dr.GetString(ordinal), UriKind.RelativeOrAbsolute, out var source) ? source : new Uri(MessageHeader.DefaultSource);
        }
        
        protected virtual string SpecVersionColumnName => "SpecVersion";
        protected virtual string GetSpecVersion(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, SpecVersionColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return MessageHeader.DefaultSpecVersion;
            }
            
            var specVersion = dr.GetString(ordinal);
            return string.IsNullOrEmpty(specVersion) ? MessageHeader.DefaultSpecVersion : specVersion;
        }
        
        protected virtual string SubjectColumnName => "Subject";
        protected virtual string? GetSubject(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, SubjectColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            
            var subject = dr.GetString(ordinal);
            return string.IsNullOrEmpty(subject) ? null : subject;
        }
        
        protected virtual string TimestampColumnName => "Timestamp";
        protected virtual DateTimeOffset GetTimeStamp(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, TimestampColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return DateTimeOffset.UtcNow;
            }

            var dataTime = dr.GetDateTime(ordinal);
            return dataTime;
        }
        
        protected virtual string TraceParentColumnName => "TraceParent";
        protected virtual TraceParent? GetTraceParent(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, TraceParentColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            
            var traceParent = dr.GetString(ordinal);
            return string.IsNullOrEmpty(traceParent) ? null : new TraceParent(traceParent);
        }

        protected virtual string TraceStateColumnName => "TraceState";
        protected virtual TraceState? GetTraceState(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, TraceStateColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }

            var traceState = dr.GetString(ordinal);
            return string.IsNullOrEmpty(traceState) ? null :  new TraceState(traceState);
        }
        
        protected virtual string WorkflowIdColumnName => "WorkflowId";

        protected virtual Id? GetWorkflowId(DbDataReader dr)
        {
            if (!TryGetOrdinal(dr, WorkflowIdColumnName, out var ordinal) || dr.IsDBNull(ordinal))
            {
                return null;
            }
            
            var workflowId = dr.GetString(ordinal);
            return string.IsNullOrEmpty(workflowId) ? null : new Id(workflowId);
        }

        private sealed class MappedRows : List<Message>
        {
            public int UnreadableCount { get; set; }
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Warning, "A duplicate was detected in the batch")]
            public static partial void DuplicateDetectedInBatch(ILogger logger);

            [LoggerMessage(LogLevel.Error, "Failed to map outbox message {MessageId} from table {OutboxTableName}; skipping unreadable row")]
            public static partial void FailedToMapOutboxMessage(ILogger logger, Exception exception, string messageId, string outboxTableName);
        }
    }
}

using System;

namespace Paramore.Brighter.Outbox.MsSql
{
    public class MsSqlQueries : IRelationDatabaseOutboxQueries, IRelationalDatabaseOutboxCountQueries, IRelationalDatabaseOutboxTopicCountQueries, IRelationalDatabaseOutboxExpiryQueries, IRelationalDatabaseOutboxCausationQueries, IRelationalDatabaseOutboxDataRefQueries
    {
        public string PagedDispatchedCommand { get; } = "SELECT * FROM (SELECT ROW_NUMBER() OVER(ORDER BY [Timestamp] DESC) AS NUMBER, * FROM {0} WHERE [Dispatched] IS NOT NULL AND [Dispatched] < @DispatchedSince) AS TBL WHERE NUMBER BETWEEN ((@PageNumber-1)*@PageSize+1) AND (@PageNumber*@PageSize) ORDER BY [Timestamp] DESC";
        public string PagedReadCommand { get; } = "SELECT * FROM (SELECT ROW_NUMBER() OVER(ORDER BY [Timestamp] DESC) AS NUMBER, * FROM {0}) AS TBL WHERE NUMBER BETWEEN ((@PageNumber-1)*@PageSize+1) AND (@PageNumber*@PageSize) ORDER BY Timestamp DESC";
        public string PagedOutstandingCommand { get; } = "SELECT * FROM (SELECT ROW_NUMBER() OVER(ORDER BY [Timestamp] ASC) AS NUMBER, * FROM {0} WHERE [Dispatched] IS NULL {1} ) AS TBL WHERE [Timestamp] < @DispatchedSince AND NUMBER BETWEEN ((@PageNumber-1)*@PageSize+1) AND (@PageNumber*@PageSize) {1} ORDER BY [Timestamp] ASC";

        /// <inheritdoc />
        public string PagedExpiredCommand { get; } = "SELECT * FROM (SELECT ROW_NUMBER() OVER(ORDER BY [Timestamp] ASC) AS NUMBER, * FROM {0} WHERE [Dispatched] IS NULL {1} ) AS TBL WHERE [Timestamp] < @DispatchedSince AND NUMBER BETWEEN ((@PageNumber-1)*@PageSize+1) AND (@PageNumber*@PageSize) {1} ORDER BY [Timestamp] ASC";
        public string PagedOutstandingCommandInStatement { get; } = "AND [Topic] NOT IN ( {0} )";
        public string AddCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage], [WorkflowId], [JobId]) " +
            "VALUES (@MessageId,@MessageType,@Topic,@Timestamp,@CorrelationId," +
            "@ReplyTo,@ContentType,@PartitionKey,@HeaderBag,@Body," +
            "@Source,@Type,@DataSchema,@Subject,@TraceParent,@TraceState,@Baggage, @WorkflowId, @JobId)";
        public string BulkAddCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage],[WorkflowId],[JobId]) " +
            "VALUES {1}";
        public string MarkDispatchedCommand { get; } = "UPDATE {0} SET [Dispatched] = @DispatchedAt WHERE [MessageId] = @MessageId";
        public string MarkMultipleDispatchedCommand { get; } = "UPDATE {0} SET [Dispatched] = @DispatchedAt WHERE [MessageId] IN ( {1} )";
        public string GetMessageCommand { get; } = "SELECT * FROM {0} WHERE [MessageId] = @MessageId";
        public string GetMessagesCommand { get; } = "SELECT * FROM {0} WHERE [MessageId] IN ( {1} )";
        public string DeleteMessagesCommand { get; } = "DELETE FROM {0} WHERE [MessageId] IN ( {1} )";

        /// <inheritdoc />
        public string GetOutstandingMessageCountCommand => "SELECT COUNT(1) FROM (SELECT TOP (@PageSize) 1 AS Outstanding FROM {0} WHERE [Dispatched] IS NULL AND [Timestamp] < @DispatchedSince) AS OutstandingMessages";

        /// <inheritdoc />
        public string GetOutstandingMessageCountByTopicCommand => "SELECT COUNT(1) FROM (SELECT TOP (@PageSize) 1 AS Outstanding FROM {0} WHERE [Dispatched] IS NULL AND [Timestamp] < @DispatchedSince AND [Topic] = @Topic COLLATE Latin1_General_100_BIN2) AS OutstandingMessages";

        /// <inheritdoc />
        public string ExpiredMessageFragment => "([Topic] IS NOT NULL AND [Timestamp] IS NOT NULL AND [Topic] = {0} COLLATE Latin1_General_100_BIN2 AND [Timestamp] < {1})";

        /// <inheritdoc />
        public DateTimeOffset EarliestTimestamp => new(1753, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public string GetNumberOfOutstandingMessagesCommand { get; } = "SELECT COUNT(1) FROM {0} WHERE [Dispatched] IS NULL";

        public string AddCausationCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage], [WorkflowId], [JobId], [CausationId]) " +
            "VALUES (@MessageId,@MessageType,@Topic,@Timestamp,@CorrelationId," +
            "@ReplyTo,@ContentType,@PartitionKey,@HeaderBag,@Body," +
            "@Source,@Type,@DataSchema,@Subject,@TraceParent,@TraceState,@Baggage, @WorkflowId, @JobId, @CausationId)";
        public string BulkAddCausationCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage],[WorkflowId],[JobId],[CausationId]) " +
            "VALUES {1}";
        public string ReplayCausationCommand { get; } = "UPDATE {0} SET [Dispatched] = NULL WHERE [CausationId] = @CausationId";
        public string CausationColumnExistsCommand { get; } = "SELECT 1 FROM sys.columns WHERE [object_id]=OBJECT_ID('{0}') AND [name]='CausationId'";

        /// <inheritdoc />
        public string AddDataRefCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage], [WorkflowId], [JobId], [DataRef]) " +
            "VALUES (@MessageId,@MessageType,@Topic,@Timestamp,@CorrelationId," +
            "@ReplyTo,@ContentType,@PartitionKey,@HeaderBag,@Body," +
            "@Source,@Type,@DataSchema,@Subject,@TraceParent,@TraceState,@Baggage, @WorkflowId, @JobId, @DataRef)";

        /// <inheritdoc />
        public string BulkAddDataRefCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage],[WorkflowId],[JobId], [DataRef]) " +
            "VALUES {1}";

        /// <inheritdoc />
        public string AddDataRefCausationCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage], [WorkflowId], [JobId], [DataRef], [CausationId]) " +
            "VALUES (@MessageId,@MessageType,@Topic,@Timestamp,@CorrelationId," +
            "@ReplyTo,@ContentType,@PartitionKey,@HeaderBag,@Body," +
            "@Source,@Type,@DataSchema,@Subject,@TraceParent,@TraceState,@Baggage, @WorkflowId, @JobId, @DataRef, @CausationId)";

        /// <inheritdoc />
        public string BulkAddDataRefCausationCommand { get; } =
            "INSERT INTO {0} ([MessageId],[MessageType],[Topic],[Timestamp],[CorrelationId]," +
            "[ReplyTo],[ContentType],[PartitionKey],[HeaderBag],[Body]," +
            "[Source],[Type],[DataSchema],[Subject],[TraceParent],[TraceState],[Baggage],[WorkflowId],[JobId], [DataRef],[CausationId]) " +
            "VALUES {1}";

        /// <inheritdoc />
        public string DataRefColumnExistsCommand { get; } = "SELECT 1 FROM sys.columns WHERE [object_id]=OBJECT_ID('{0}') AND [name]='DataRef'";
    }
}

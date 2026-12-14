using System;

namespace Paramore.Brighter.Outbox.MySql
{
    public class MySqlQueries : IRelationDatabaseOutboxQueries, IRelationalDatabaseOutboxCountQueries, IRelationalDatabaseOutboxTopicCountQueries, IRelationalDatabaseOutboxExpiryQueries, IRelationalDatabaseOutboxCausationQueries, IRelationalDatabaseOutboxDataRefQueries
    {
        public string PagedDispatchedCommand { get; } = "SELECT * FROM {0} WHERE `Dispatched` IS NOT NULL AND `Dispatched` < @DispatchedSince ORDER BY `Timestamp` DESC LIMIT @Take OFFSET @Skip";
        public string PagedReadCommand { get; } = "SELECT * FROM {0} ORDER BY `Timestamp` ASC LIMIT @Take OFFSET @Skip";
        public string PagedOutstandingCommand { get; } = "SELECT * FROM {0} WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince {1} ORDER BY Timestamp DESC LIMIT @Take OFFSET @Skip";

        /// <inheritdoc />
        public string PagedExpiredCommand { get; } = "SELECT * FROM {0} WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince {1} ORDER BY Timestamp DESC LIMIT @Take OFFSET @Skip";
        public string PagedOutstandingCommandInStatement { get; } = "AND `Topic` NOT IN ( {0} )";
        public string AddCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`, `WorkflowId`, `JobId`) " +
            "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, @Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage,  @WorkflowId, @JobId);";
        public string BulkAddCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`,  `WorkflowId`, `JobId`) " +
            "VALUES {1}";
        public string MarkDispatchedCommand { get; } = "UPDATE {0} SET `Dispatched` = @DispatchedAt WHERE `MessageId` = @MessageId";
        public string MarkMultipleDispatchedCommand { get; } = "UPDATE {0} SET `Dispatched` = @DispatchedAt WHERE `MessageId` IN ( {1} )";
        public string GetMessageCommand { get; } = "SELECT * FROM {0} WHERE `MessageId` = @MessageId";
        public string GetMessagesCommand { get; } = "SELECT * FROM {0} WHERE `MessageId` IN ( {1} ) ORDER BY `Timestamp` ASC";
        public string DeleteMessagesCommand { get; } = "DELETE FROM {0} WHERE `MessageId` IN ( {1} )";

        /// <inheritdoc />
        public string GetOutstandingMessageCountCommand => "SELECT COUNT(1) FROM (SELECT 1 FROM {0} WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince LIMIT @Take) AS OutstandingMessages";

        /// <inheritdoc />
        public string GetOutstandingMessageCountByTopicCommand => "SELECT COUNT(1) FROM (SELECT 1 FROM {0} WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince AND `Topic` = CAST(@Topic AS BINARY) LIMIT @Take) AS OutstandingMessages";

        /// <inheritdoc />
        public string ExpiredMessageFragment => "(`Topic` IS NOT NULL AND `Timestamp` IS NOT NULL AND `Topic` = CAST({0} AS BINARY) AND `Timestamp` < {1})";

        /// <inheritdoc />
        public DateTimeOffset EarliestTimestamp => new(1970, 1, 1, 0, 0, 1, TimeSpan.Zero);

        public string GetNumberOfOutstandingMessagesCommand { get; } = "SELECT COUNT(1) FROM {0} WHERE `Dispatched` IS NULL";

        public string AddCausationCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`, `WorkflowId`, `JobId`, `CausationId`) " +
            "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, @Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage,  @WorkflowId, @JobId, @CausationId);";
        public string BulkAddCausationCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`,  `WorkflowId`, `JobId`, `CausationId`) " +
            "VALUES {1}";
        public string ReplayCausationCommand { get; } = "UPDATE {0} SET `Dispatched` = NULL WHERE `CausationId` = @CausationId";
        public string CausationColumnExistsCommand { get; } = "SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = '{0}' AND column_name = 'CausationId'";

        /// <inheritdoc />
        public string AddDataRefCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`, `WorkflowId`, `JobId`, `DataRef`) " +
            "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, @Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage,  @WorkflowId, @JobId, @DataRef);";

        /// <inheritdoc />
        public string BulkAddDataRefCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`,  `WorkflowId`, `JobId`, `DataRef`) " +
            "VALUES {1}";

        /// <inheritdoc />
        public string AddDataRefCausationCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`, `WorkflowId`, `JobId`, `DataRef`, `CausationId`) " +
            "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, @Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage,  @WorkflowId, @JobId, @DataRef, @CausationId);";

        /// <inheritdoc />
        public string BulkAddDataRefCausationCommand { get; } =
            "INSERT INTO {0} (`MessageId`, `MessageType`, `Topic`, `Timestamp`, `CorrelationId`, `ReplyTo`, `ContentType`, `PartitionKey`, `HeaderBag`, `Body`, `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`,  `WorkflowId`, `JobId`, `DataRef`, `CausationId`) " +
            "VALUES {1}";

        /// <inheritdoc />
        public string DataRefColumnExistsCommand { get; } = "SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = '{0}' AND column_name = 'DataRef'";
    }
}

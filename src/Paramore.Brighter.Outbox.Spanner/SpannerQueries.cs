using System;

namespace Paramore.Brighter.Outbox.Spanner;

public class SpannerQueries : IRelationDatabaseOutboxQueries, IRelationalDatabaseOutboxCountQueries, IRelationalDatabaseOutboxTopicCountQueries, IRelationalDatabaseOutboxExpiryQueries, IRelationalDatabaseOutboxCausationQueries, IRelationalDatabaseOutboxDataRefQueries
{
    /// <inheritdoc />
    public string PagedDispatchedCommand => "SELECT * FROM `{0}` WHERE `Dispatched` IS NOT NULL AND `Dispatched` < @DispatchedSince ORDER BY `Timestamp` DESC LIMIT @Take OFFSET @Skip";

    /// <inheritdoc />
    public string PagedReadCommand => "SELECT * FROM `{0}` ORDER BY `Timestamp` ASC LIMIT @Take OFFSET @Skip";
    
    /// <inheritdoc />
    public string PagedOutstandingCommand => "SELECT * FROM `{0}` WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince {1} ORDER BY `Timestamp` DESC LIMIT @Take OFFSET @Skip";

    /// <inheritdoc />
    public string PagedExpiredCommand => "SELECT * FROM `{0}` WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince {1} ORDER BY `Timestamp` DESC LIMIT @Take OFFSET @Skip";

    /// <inheritdoc />
    public string PagedOutstandingCommandInStatement => "AND `Topic` NOT IN ( {0} )";

    /// <inheritdoc />
    public string AddCommand => 
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`) " +
        "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, " +
            "@Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage, @WorkflowId, @JobId)";
    /// <inheritdoc />
    public string BulkAddCommand => 
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`) " +
        "VALUES {1}";
    
    /// <inheritdoc />
    public string MarkDispatchedCommand => "UPDATE `{0}` SET `Dispatched` = @DispatchedAt WHERE `MessageId` = @MessageId";

    /// <inheritdoc />
    public string MarkMultipleDispatchedCommand => "UPDATE `{0}` SET `Dispatched` = @DispatchedAt WHERE `MessageId` IN ( {1} )";

    /// <inheritdoc />
    public string GetMessageCommand => "SELECT * FROM `{0}` WHERE `MessageId` = @MessageId"; 

    /// <inheritdoc />
    public string GetMessagesCommand => "SELECT * FROM `{0}` WHERE `MessageId` IN ( {1} ) ORDER BY `Timestamp` ASC";
    
    /// <inheritdoc />
    public string DeleteMessagesCommand => "DELETE FROM `{0}` WHERE `MessageId` IN ( {1} )";

    /// <inheritdoc />
    public string GetOutstandingMessageCountCommand => "SELECT COUNT(1) FROM (SELECT 1 FROM `{0}` WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince LIMIT @Take) AS OutstandingMessages";

    /// <inheritdoc />
    public string GetOutstandingMessageCountByTopicCommand => "SELECT COUNT(1) FROM (SELECT 1 FROM `{0}` WHERE `Dispatched` IS NULL AND `Timestamp` < @TimestampSince AND `Topic` = @Topic LIMIT @Take) AS OutstandingMessages";

    /// <inheritdoc />
    public string ExpiredMessageFragment => "(`Topic` IS NOT NULL AND `Timestamp` IS NOT NULL AND `Topic` = {0} AND `Timestamp` < {1})";

    /// <inheritdoc />
    public DateTimeOffset EarliestTimestamp => DateTimeOffset.MinValue;

    /// <inheritdoc />
    public string GetNumberOfOutstandingMessagesCommand => "SELECT COUNT(1) FROM `{0}` WHERE `Dispatched` IS NULL";

    /// <inheritdoc />
    public string AddCausationCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `CausationId`) " +
        "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, " +
            "@Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage, @WorkflowId, @JobId, @CausationId)";

    /// <inheritdoc />
    public string BulkAddCausationCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `CausationId`) " +
        "VALUES {1}";

    /// <inheritdoc />
    public string ReplayCausationCommand => "UPDATE `{0}` SET `Dispatched` = NULL WHERE `CausationId` = @CausationId";

    /// <inheritdoc />
    public string CausationColumnExistsCommand => "SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = '{0}' AND COLUMN_NAME = 'CausationId'";

    /// <inheritdoc />
    public string AddDataRefCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `DataRef`) " +
        "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, " +
            "@Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage, @WorkflowId, @JobId, @DataRef)";

    /// <inheritdoc />
    public string BulkAddDataRefCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `DataRef`) " +
        "VALUES {1}";

    /// <inheritdoc />
    public string AddDataRefCausationCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `DataRef`, `CausationId`) " +
        "VALUES (@MessageId, @MessageType, @Topic, @Timestamp, @CorrelationId, @ReplyTo, @ContentType, @PartitionKey, @HeaderBag, @Body, " +
            "@Source, @Type, @DataSchema, @Subject, @TraceParent, @TraceState, @Baggage, @WorkflowId, @JobId, @DataRef, @CausationId)";

    /// <inheritdoc />
    public string BulkAddDataRefCausationCommand =>
        "INSERT INTO `{0}` " +
        "(`MessageId`,`MessageType`,`Topic`,`Timestamp`,`CorrelationId`,`ReplyTo`,`ContentType`,`PartitionKey`,`HeaderBag`,`Body`" +
        ",`Source`,`Type`,`DataSchema`,`Subject`,`TraceParent`,`TraceState`,`Baggage`, `WorkflowId`, `JobId`, `DataRef`, `CausationId`) " +
        "VALUES {1}";

    /// <inheritdoc />
    public string DataRefColumnExistsCommand => "SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = '{0}' AND COLUMN_NAME = 'DataRef'";
}

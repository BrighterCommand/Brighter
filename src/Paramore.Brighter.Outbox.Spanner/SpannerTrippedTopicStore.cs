#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Google.Cloud.Spanner.Data;
using Grpc.Core;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Spanner;

namespace Paramore.Brighter.Outbox.Spanner;

/// <summary>
/// Shares tripped topics between instances through a table in the outbox's Spanner database.
/// </summary>
/// <remarks>
/// The store keeps one row per topic, keeps the later of the stored and written stamps, and marks a row ended rather than
/// deleting it. Each write and each end of expired trips runs in one read-write transaction of <c>UPDATE ... THEN RETURN</c>
/// statements, and a read is a single-use <c>SELECT</c>.
/// </remarks>
public class SpannerTrippedTopicStore : RelationDatabaseTrippedTopicStore
{
    private const string DEFAULT_TABLE_NAME = "BrighterTrippedTopics";

    /// <summary>
    /// Creates a store over the trip table.
    /// </summary>
    /// <param name="connectionProvider">Provides the connection to the database that holds the trip table.</param>
    /// <param name="tableName">The name of the trip table.</param>
    /// <param name="commandTimeout">
    /// How long a command may run, rounded up to whole seconds with a minimum of one. Null means 2 seconds, the default store timeout.
    /// </param>
    public SpannerTrippedTopicStore(
        IAmARelationalDbConnectionProvider connectionProvider,
        string tableName = DEFAULT_TABLE_NAME,
        TimeSpan? commandTimeout = null)
        : base(connectionProvider, QualifiedTable(tableName), commandTimeout)
    {
    }

    /// <summary>
    /// Creates a store over the trip table in the database a relational database configuration names.
    /// </summary>
    /// <param name="configuration">The configuration whose connection string names the database that holds the trip table.</param>
    /// <param name="tableName">The name of the trip table.</param>
    /// <param name="commandTimeout">
    /// How long a command may run, rounded up to whole seconds with a minimum of one. Null means 2 seconds, the default store timeout.
    /// </param>
    public SpannerTrippedTopicStore(
        IAmARelationalDatabaseConfiguration configuration,
        string tableName = DEFAULT_TABLE_NAME,
        TimeSpan? commandTimeout = null)
        : this(new SpannerConnectionProvider(configuration), tableName, commandTimeout)
    {
    }

    /// <summary>
    /// Gets the SQL that creates the trip table. Run <see cref="GetIndexDDL"/> as a separate statement for its index.
    /// </summary>
    /// <param name="tableName">The name of the trip table.</param>
    /// <returns>The DDL, safe to run more than once.</returns>
    public static string GetDDL(string tableName)
    {
        var qualifiedTable = QualifiedTable(tableName);

        return $"""
                CREATE TABLE IF NOT EXISTS {qualifiedTable} (
                    `Topic` STRING(255) NOT NULL,
                    `TripTime` TIMESTAMP NOT NULL,
                    `PriorTripTime` TIMESTAMP,
                    `EndedAt` TIMESTAMP
                ) PRIMARY KEY (`Topic`)
                """;
    }

    /// <summary>
    /// Gets the SQL that creates the secondary index that serves the ranged update of ending expired trips.
    /// </summary>
    /// <remarks>Spanner has no inline index syntax, so the index is a statement of its own, run after the table's DDL.</remarks>
    /// <param name="tableName">The name of the trip table.</param>
    /// <returns>The CREATE INDEX statement, safe to run more than once.</returns>
    public static string GetIndexDDL(string tableName) =>
        $"CREATE INDEX IF NOT EXISTS `idx_{tableName}_EndedAt_TripTime` ON {QualifiedTable(tableName)} (`EndedAt`, `TripTime`)";

    /// <summary>
    /// Gets the SQL that deletes the rows marked ended before a cutoff.
    /// </summary>
    /// <remarks>Bind <c>@EndedBefore</c> as a timestamp (<see cref="DbType.DateTime"/>, UTC) and run it in a read-write transaction.</remarks>
    /// <param name="tableName">The name of the trip table.</param>
    /// <returns>The parameterised DELETE.</returns>
    public static string GetPurgeSql(string tableName) =>
        $"DELETE FROM {QualifiedTable(tableName)} WHERE `EndedAt` IS NOT NULL AND `EndedAt` < @EndedBefore";

    /// <inheritdoc />
    /// <remarks>
    /// Spanner aborts a read-write transaction that conflicts with another and asks the caller to run it again, so an
    /// <c>ABORTED</c> status, raised by the client as a <see cref="SpannerException"/> or by the transport as an
    /// <see cref="RpcException"/>, is retried.
    /// </remarks>
    protected override bool IsDeadlock(Exception exception) =>
        exception is SpannerException { ErrorCode: ErrorCode.Aborted } or RpcException { StatusCode: StatusCode.Aborted };

    /// <inheritdoc />
    protected override void AddStampParameter(DbCommand command, string name, DateTimeOffset stamp) =>
        AddParameter(command, name, DbType.DateTime, stamp.UtcDateTime);

    /// <inheritdoc />
    protected override DateTimeOffset ReadStamp(DbDataReader reader, int ordinal) =>
        new(DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc), TimeSpan.Zero);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<TopicTrip>> EndExpiredOnceAsync(
        TripWindow window,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
#if NET
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#else
        using var transaction = connection.BeginTransaction();
#endif
        var trips = await QueryTripsAsync(
            connection, transaction,
            $"UPDATE {QualifiedTableName} SET `EndedAt` = @now WHERE `EndedAt` IS NULL AND `TripTime` <= @cutoff THEN RETURN `Topic`, `TripTime`",
            [("@now", window.Now), ("@cutoff", window.Cutoff)], cancellationToken).ConfigureAwait(false);

#if NET
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
#else
        transaction.Commit();
#endif
        return trips;
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<TopicTrip>> ReadLiveOnceAsync(
        TripWindow window,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await QueryTripsAsync(
            connection, null,
            $"SELECT `Topic`, `TripTime` FROM {QualifiedTableName} WHERE `EndedAt` IS NULL AND `TripTime` > @cutoff",
            [("@cutoff", window.Cutoff)], cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<TripWriteResult>> WriteOnceAsync(
        IReadOnlyList<TopicTrip> trips,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var inOrdinalTopicOrder = InOrdinalTopicOrder(trips);

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
#if NET
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#else
        using var transaction = connection.BeginTransaction();
#endif
        var results = new List<TripWriteResult>(inOrdinalTopicOrder.Count);
        foreach (var trip in inOrdinalTopicOrder)
        {
            var result = await UpdateAsync(connection, transaction, trip, cancellationToken).ConfigureAwait(false)
                         ?? await InsertAsync(connection, transaction, trip, cancellationToken).ConfigureAwait(false);
            results.Add(result);
        }

#if NET
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
#else
        transaction.Commit();
#endif
        return results;
    }

    private async Task<TripWriteResult?> UpdateAsync(
        DbConnection connection,
        DbTransaction transaction,
        TopicTrip trip,
        CancellationToken cancellationToken) =>
        await ReturnedResultAsync(
            connection, transaction, trip,
            $"""
            UPDATE {QualifiedTableName}
            SET `PriorTripTime` = CASE WHEN `EndedAt` IS NULL THEN `TripTime` END,
                `EndedAt` = CASE WHEN `EndedAt` IS NOT NULL AND {StampParameter(0)} <= `TripTime` THEN `EndedAt` END,
                `TripTime` = GREATEST({StampParameter(0)}, `TripTime`)
            WHERE `Topic` = {TopicParameter(0)}
            THEN RETURN `Topic`, `PriorTripTime`, `TripTime`, `EndedAt`
            """,
            cancellationToken).ConfigureAwait(false);

    private async Task<TripWriteResult> InsertAsync(
        DbConnection connection,
        DbTransaction transaction,
        TopicTrip trip,
        CancellationToken cancellationToken) =>
        (await ReturnedResultAsync(
            connection, transaction, trip,
            $"""
            INSERT INTO {QualifiedTableName} (`Topic`, `TripTime`, `PriorTripTime`, `EndedAt`)
            VALUES ({TopicParameter(0)}, {StampParameter(0)}, NULL, NULL)
            THEN RETURN `Topic`, `PriorTripTime`, `TripTime`, `EndedAt`
            """,
            cancellationToken).ConfigureAwait(false))!.Value;

    private async Task<TripWriteResult?> ReturnedResultAsync(
        DbConnection connection,
        DbTransaction transaction,
        TopicTrip trip,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = sql;
        AddTripParameters(command, [trip]);

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        TripWriteResult? result = null;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            result = ToResult(reader);

        return result;
    }

    private static string QualifiedTable(string tableName)
    {
        RequireSafeNames(tableName, null);

        return $"`{tableName}`";
    }
}

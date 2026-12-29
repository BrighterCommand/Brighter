#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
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
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Outbox.Sqlite;

/// <summary>
/// Shares tripped topics between instances through a table in the outbox's Sqlite database.
/// </summary>
/// <remarks>
/// The store keeps one row per topic, keeps the later of the stored and written stamps, and marks a row ended rather than
/// deleting it. Stamps are stored as UTC ticks in an <c>INTEGER</c> column, because Sqlite has no exact native time type.
/// Microsoft.Data.Sqlite runs a step that is blocked on a lock synchronously, so each call runs on the thread pool and its
/// caller stops waiting when the token is cancelled. Writes through one store run one at a time, so they do not compete
/// with each other for the database's single write lock; a write waits for the one before it, and each command's
/// timeout starts only when that write reaches the database.
/// </remarks>
public class SqliteTrippedTopicStore : RelationDatabaseTrippedTopicStore
{
    private const string DEFAULT_TABLE_NAME = "BrighterTrippedTopics";
    private const int SQLITE_BUSY_SNAPSHOT = 517;

    private readonly SqliteAbandonOnCancelGuard _abandonOnCancelGuard = new(offloadUncancellableCalls: true);
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Creates a store over the trip table.
    /// </summary>
    /// <param name="connectionProvider">Provides the connection to the database that holds the trip table.</param>
    /// <param name="tableName">The name of the trip table.</param>
    /// <param name="commandTimeout">
    /// How long a command may run, rounded up to whole seconds with a minimum of one. Null means 2 seconds, the default store timeout.
    /// </param>
    public SqliteTrippedTopicStore(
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
    public SqliteTrippedTopicStore(
        IAmARelationalDatabaseConfiguration configuration,
        string tableName = DEFAULT_TABLE_NAME,
        TimeSpan? commandTimeout = null)
        : this(new SqliteConnectionProvider(configuration), tableName, commandTimeout)
    {
    }

    /// <summary>
    /// Gets the SQL that creates the trip table and the secondary index that serves the read's ranged update.
    /// </summary>
    /// <param name="tableName">The name of the trip table.</param>
    /// <returns>The DDL, safe to run more than once.</returns>
    public static string GetDDL(string tableName)
    {
        var qualifiedTable = QualifiedTable(tableName);

        return $"""
                CREATE TABLE IF NOT EXISTS {qualifiedTable} (
                    Topic TEXT NOT NULL PRIMARY KEY,
                    TripTime INTEGER NOT NULL,
                    PriorTripTime INTEGER NULL,
                    EndedAt INTEGER NULL
                );
                CREATE INDEX IF NOT EXISTS idx_{tableName}_EndedAt_TripTime ON {qualifiedTable} (EndedAt, TripTime);
                """;
    }

    /// <summary>
    /// Gets the SQL that deletes the rows marked ended before a cutoff. Bind <c>@EndedBefore</c> as UTC ticks.
    /// </summary>
    /// <param name="tableName">The name of the trip table.</param>
    /// <returns>The parameterised DELETE.</returns>
    public static string GetPurgeSql(string tableName) =>
        $"DELETE FROM {QualifiedTable(tableName)} WHERE EndedAt IS NOT NULL AND EndedAt < @EndedBefore;";

    /// <inheritdoc />
    /// <remarks>
    /// Only a stale WAL snapshot, <c>SQLITE_BUSY_SNAPSHOT</c>, is retried. A plain <c>SQLITE_BUSY</c> is not, because
    /// Microsoft.Data.Sqlite already retried it until the command timeout.
    /// </remarks>
    protected override bool IsDeadlock(Exception exception) =>
        exception is SqliteException { SqliteExtendedErrorCode: SQLITE_BUSY_SNAPSHOT };

    /// <inheritdoc />
    protected override void AddStampParameter(DbCommand command, string name, DateTimeOffset stamp) =>
        AddParameter(command, name, DbType.Int64, stamp.UtcTicks);

    /// <inheritdoc />
    protected override DateTimeOffset ReadStamp(DbDataReader reader, int ordinal) =>
        new(reader.GetInt64(ordinal), TimeSpan.Zero);

    /// <inheritdoc />
    protected override Task<IReadOnlyList<TopicTrip>> EndExpiredOnceAsync(
        TripWindow window,
        CancellationToken cancellationToken) =>
        _abandonOnCancelGuard.RunAsync(() => EndExpiredCoreAsync(window, cancellationToken), false, cancellationToken);

    /// <inheritdoc />
    protected override Task<IReadOnlyList<TopicTrip>> ReadLiveOnceAsync(
        TripWindow window,
        CancellationToken cancellationToken) =>
        _abandonOnCancelGuard.RunAsync(() => ReadLiveCoreAsync(window, cancellationToken), false, cancellationToken);

    /// <inheritdoc />
    protected override Task<IReadOnlyList<TripWriteResult>> WriteOnceAsync(
        IReadOnlyList<TopicTrip> trips,
        CancellationToken cancellationToken) =>
        _abandonOnCancelGuard.RunAsync(() => WriteCoreAsync(trips, cancellationToken), false, cancellationToken);

    private async Task<IReadOnlyList<TopicTrip>> EndExpiredCoreAsync(TripWindow window, CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await QueryTripsAsync(
            connection, null,
            $"UPDATE {QualifiedTableName} SET EndedAt = @now WHERE EndedAt IS NULL AND TripTime <= @cutoff RETURNING Topic, TripTime;",
            [("@now", window.Now), ("@cutoff", window.Cutoff)], cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<TopicTrip>> ReadLiveCoreAsync(TripWindow window, CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await QueryTripsAsync(
            connection, null,
            $"SELECT Topic, TripTime FROM {QualifiedTableName} WHERE EndedAt IS NULL AND TripTime > @cutoff;",
            [("@cutoff", window.Cutoff)], cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<TripWriteResult>> WriteCoreAsync(
        IReadOnlyList<TopicTrip> trips,
        CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await UpsertAsync(trips, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<IReadOnlyList<TripWriteResult>> UpsertAsync(
        IReadOnlyList<TopicTrip> trips,
        CancellationToken cancellationToken)
    {
        var inOrdinalTopicOrder = InOrdinalTopicOrder(trips);

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = CreateCommand(connection);
        command.CommandText = UpsertStatement(inOrdinalTopicOrder.Count);
        AddTripParameters(command, inOrdinalTopicOrder);

        var results = new List<TripWriteResult>(inOrdinalTopicOrder.Count);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(ToResult(reader));

        return results;
    }

    private string UpsertStatement(int count)
    {
        var values = TripValuesList(count);

        return $"""
                INSERT INTO {QualifiedTableName} AS t (Topic, TripTime)
                VALUES {values}
                ON CONFLICT (Topic) DO UPDATE SET
                    PriorTripTime = CASE WHEN t.EndedAt IS NULL THEN t.TripTime END,
                    EndedAt = CASE WHEN t.EndedAt IS NOT NULL AND excluded.TripTime <= t.TripTime THEN t.EndedAt END,
                    TripTime = max(t.TripTime, excluded.TripTime)
                RETURNING Topic, PriorTripTime, TripTime, EndedAt;
                """;
    }

    private static string QualifiedTable(string tableName)
    {
        RequireSafeNames(tableName, null);

        return $"\"{tableName}\"";
    }
}

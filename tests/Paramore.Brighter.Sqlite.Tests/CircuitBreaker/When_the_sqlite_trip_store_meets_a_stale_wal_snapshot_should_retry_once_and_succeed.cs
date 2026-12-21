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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStoreBusyRetryTests
{
    private const int SQLITE_BUSY = 5;
    private const int SQLITE_BUSY_SNAPSHOT = 517;

    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_busy_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;

    public SqliteTrippedTopicStoreBusyRetryTests()
    {
        _connectionProvider = new SqliteConnectionProvider(
            new RelationalDatabaseConfiguration($"Data Source={_databasePath};Pooling=False"));
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = SqliteTrippedTopicStore.GetDDL(_tableName);
        await command.ExecuteNonQueryAsync();
    }

    [After(HookType.Test)]
    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
        return Task.CompletedTask;
    }

    [Test]
    public async Task When_the_sqlite_trip_store_meets_a_stale_wal_snapshot_should_retry_once_and_succeed()
    {
        // Arrange
        var provider = new FailingFirstConnectionProvider(
            _connectionProvider, new SqliteException("database is locked", SQLITE_BUSY, SQLITE_BUSY_SNAPSHOT));
        var store = new SqliteTrippedTopicStore(provider, _tableName);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");

        // Act
        var result = await Assert.That(await store.WriteAsync([new TopicTrip(topic, s_stamp)])).HasSingleItem();

        // Assert
        await Assert.That(result.Topic).IsEqualTo(topic);
        await Assert.That(result.StoredTripTime).IsEqualTo(s_stamp);
        await Assert.That(provider.Attempts).IsEqualTo(2);
    }

    [Test]
    public async Task When_the_sqlite_trip_store_meets_a_plain_busy_should_throw_without_retrying()
    {
        // Arrange
        var failure = new SqliteException("database is locked", SQLITE_BUSY, SQLITE_BUSY);
        var provider = new FailingFirstConnectionProvider(_connectionProvider, failure);
        var store = new SqliteTrippedTopicStore(provider, _tableName);

        // Act
        var thrown = await Assert.That(() => store.WriteAsync([new TopicTrip(new RoutingKey($"orders-{Uuid.NewAsString()}"), s_stamp)])).ThrowsExactly<SqliteException>();

        // Assert
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(provider.Attempts).IsEqualTo(1);
    }
}

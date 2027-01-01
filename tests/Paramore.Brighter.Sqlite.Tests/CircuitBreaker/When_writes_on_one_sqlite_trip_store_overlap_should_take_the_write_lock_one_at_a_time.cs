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
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStoreWriteSerialisationTests
{
    private const int OVERLAPPING_WRITES = 10;

    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_lockHeldFor = TimeSpan.FromMilliseconds(500);
    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_serialised_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;
    private DbConnection? _holder;

    public SqliteTrippedTopicStoreWriteSerialisationTests()
    {
        _connectionProvider = new SqliteConnectionProvider(
            new RelationalDatabaseConfiguration($"Data Source={_databasePath};Pooling=False"));
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;");
        await ExecuteAsync(connection, SqliteTrippedTopicStore.GetDDL(_tableName));
    }

    [After(HookType.Test)]
    public async Task DisposeAsync()
    {
        if (_holder != null)
        {
            await _holder.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
    }

    [Test]
    public async Task When_writes_on_one_sqlite_trip_store_overlap_should_take_the_write_lock_one_at_a_time()
    {
        // Arrange
        var countingProvider = new OpenConnectionCountingProvider(_connectionProvider);
        var store = new SqliteTrippedTopicStore(countingProvider, _tableName, s_commandTimeout);
        var trips = Enumerable.Range(0, OVERLAPPING_WRITES)
            .Select(i => new TopicTrip(new RoutingKey($"topic-{i}-{Uuid.NewAsString()}"), s_stamp))
            .ToArray();
        _holder = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(_holder, "BEGIN IMMEDIATE");

        // Act
        var writes = trips.Select(trip => store.WriteAsync([trip])).ToArray();
        await Task.Delay(s_lockHeldFor);
        await ExecuteAsync(_holder, "COMMIT");
        var results = await Task.WhenAll(writes);

        // Assert
        await Assert.That(results.Length).IsEqualTo(OVERLAPPING_WRITES);
        await Assert.That(countingProvider.MostOpenAtOnce).IsEqualTo(1);
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

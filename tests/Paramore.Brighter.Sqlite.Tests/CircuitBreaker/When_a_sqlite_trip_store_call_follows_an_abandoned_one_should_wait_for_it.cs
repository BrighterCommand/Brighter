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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStoreAbandonedCallTests
{
    private static readonly TimeSpan s_cancelAfter = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripLength = TimeSpan.FromSeconds(50);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_abandoned_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;
    private DbConnection? _holder;

    public SqliteTrippedTopicStoreAbandonedCallTests()
    {
        _connectionProvider = new SqliteConnectionProvider(
            new RelationalDatabaseConfiguration($"Data Source={_databasePath};Pooling=False"));
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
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
    public async Task When_a_sqlite_trip_store_call_follows_an_abandoned_one_should_wait_for_it()
    {
        // Arrange
        var store = new SqliteTrippedTopicStore(_connectionProvider, _tableName, s_commandTimeout);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        _holder = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(_holder, "BEGIN IMMEDIATE");
        using var cancelTheWrite = new CancellationTokenSource(s_cancelAfter);
        var abandonedWrite = store.WriteAsync([new TopicTrip(topic, s_stamp)], cancelTheWrite.Token);
        await Assert.That(() => abandonedWrite).Throws<OperationCanceledException>();
        using var neverCancelled = new CancellationTokenSource();

        // Act
        var read = store.ReadLiveAsync(new TripWindow(s_stamp.AddSeconds(1), s_tripLength), neverCancelled.Token);
        await Task.WhenAny(read, Task.Delay(s_settle));
        var completedWhileTheLockWasHeld = read.IsCompleted;
        await ExecuteAsync(_holder, "ROLLBACK");
        var live = await read;

        // Assert
        await Assert.That(completedWhileTheLockWasHeld).IsFalse().Because("the read should wait for the abandoned write to finish");
        await Assert.That(live).IsEquivalentTo([new TopicTrip(topic, s_stamp)], CollectionOrdering.Matching);
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

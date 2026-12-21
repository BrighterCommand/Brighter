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
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStoreUncancellableCallTests
{
    private const int GATE_BOUND_IN_MILLISECONDS = 5_000;

    private static readonly TimeSpan s_returnWithin = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(5);
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripLength = TimeSpan.FromSeconds(50);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_uncancellable_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;
    private DbConnection? _holder;

    public SqliteTrippedTopicStoreUncancellableCallTests()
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
    public async Task When_a_sqlite_trip_store_call_has_an_uncancellable_token_should_not_block_its_caller()
    {
        // Arrange
        var store = new SqliteTrippedTopicStore(_connectionProvider, _tableName, s_commandTimeout);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        await HoldTheWriteLockAsync();

        // Act
        var stopwatch = Stopwatch.StartNew();
        var write = store.WriteAsync([new TopicTrip(topic, s_now)], CancellationToken.None);
        var writeReturnedAfter = stopwatch.Elapsed;
        stopwatch.Restart();
        var endExpired = store.EndExpiredAsync(new TripWindow(s_now, s_tripLength), CancellationToken.None);
        var endExpiredReturnedAfter = stopwatch.Elapsed;
        var completedWhileHeld = write.IsCompleted || endExpired.IsCompleted;
        await ReleaseTheWriteLockAsync();
        await Task.WhenAny(Task.WhenAll(write, endExpired));

        // Assert
        await Assert.That(writeReturnedAfter < s_returnWithin).IsTrue().Because($"WriteAsync returned after {writeReturnedAfter}");
        await Assert.That(endExpiredReturnedAfter < s_returnWithin).IsTrue().Because($"EndExpiredAsync returned after {endExpiredReturnedAfter}");
        await Assert.That(completedWhileHeld).IsFalse();
        await Assert.That(write.IsCompletedSuccessfully && endExpired.IsCompletedSuccessfully).IsTrue();
    }

    [Test]
    public async Task When_a_sqlite_trip_store_read_has_an_uncancellable_token_should_run_off_the_calling_thread()
    {
        // Arrange
        using var gate = new ManualResetEventSlim(false);
        var store = new SqliteTrippedTopicStore(
            new GatedConnectionProvider(_connectionProvider, gate, GATE_BOUND_IN_MILLISECONDS), _tableName, s_commandTimeout);

        // Act
        var stopwatch = Stopwatch.StartNew();
        var read = store.ReadLiveAsync(new TripWindow(s_now, s_tripLength), CancellationToken.None);
        var returnedAfter = stopwatch.Elapsed;
        var completedWhileGated = read.IsCompleted;
        gate.Set();
        var live = await read;

        // Assert
        await Assert.That(returnedAfter < s_returnWithin).IsTrue().Because($"ReadLiveAsync returned after {returnedAfter}");
        await Assert.That(completedWhileGated).IsFalse();
        await Assert.That(live).IsEmpty();
    }

    private async Task HoldTheWriteLockAsync()
    {
        _holder = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(_holder, "BEGIN IMMEDIATE");
    }

    private async Task ReleaseTheWriteLockAsync() => await ExecuteAsync(_holder!, "ROLLBACK");

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

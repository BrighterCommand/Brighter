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
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStoreHeldWriteLockTests
{
    private const int SQLITE_BUSY = 5;

    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_atLeast = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan s_lessThan = TimeSpan.FromMilliseconds(1_800);
    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_heldwrite_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;
    private DbConnection? _holder;

    public SqliteTrippedTopicStoreHeldWriteLockTests()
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
    public async Task When_a_sqlite_write_lock_is_held_past_the_command_timeout_should_fail_without_a_retry()
    {
        // Arrange
        var recordingProvider = new RecordingConnectionProvider(_connectionProvider);
        var store = new SqliteTrippedTopicStore(recordingProvider, _tableName, s_commandTimeout);
        _holder = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(_holder, "BEGIN IMMEDIATE");

        // Act
        var stopwatch = Stopwatch.StartNew();
        var thrown = await Assert.That(() => store.WriteAsync([new TopicTrip(new RoutingKey($"orders-{Uuid.NewAsString()}"), s_stamp)])).ThrowsExactly<SqliteException>();
        var elapsed = stopwatch.Elapsed;

        // Assert
        await Assert.That(thrown.SqliteErrorCode).IsEqualTo(SQLITE_BUSY);
        await Assert.That(recordingProvider.ExecutedCommands).HasSingleItem();
        await Assert.That(elapsed).IsBetween(s_atLeast, s_lessThan);
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

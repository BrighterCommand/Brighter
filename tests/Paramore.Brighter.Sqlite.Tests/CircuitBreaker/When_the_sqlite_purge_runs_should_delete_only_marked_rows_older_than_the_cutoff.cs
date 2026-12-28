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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicStorePurgeTests
{
    private static readonly DateTimeOffset s_midday = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripLength = TimeSpan.FromSeconds(50);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_purge_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SqliteConnectionProvider _connectionProvider;

    public SqliteTrippedTopicStorePurgeTests()
    {
        _connectionProvider = new SqliteConnectionProvider(
            new RelationalDatabaseConfiguration($"Data Source={_databasePath};Pooling=False"));
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(connection, "PRAGMA journal_mode=WAL");
        await ExecuteAsync(connection, SqliteTrippedTopicStore.GetDDL(_tableName));
    }

    [After(HookType.Test)]
    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
        return Task.CompletedTask;
    }

    [Test]
    public async Task When_the_sqlite_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff()
    {
        // Arrange
        var store = new SqliteTrippedTopicStore(_connectionProvider, _tableName);
        var endedLongAgo = new RoutingKey($"ended-long-ago-{Uuid.NewAsString()}");
        var endedRecently = new RoutingKey($"ended-recently-{Uuid.NewAsString()}");
        var neverEnded = new RoutingKey($"never-ended-{Uuid.NewAsString()}");
        var revived = new RoutingKey($"revived-{Uuid.NewAsString()}");
        var longAgo = s_midday;
        var recently = s_midday.AddMinutes(30);
        var cutoff = s_midday.AddMinutes(15);

        await store.WriteAsync([new TopicTrip(endedLongAgo, longAgo), new TopicTrip(revived, longAgo)]);
        await store.EndExpiredAsync(new TripWindow(longAgo.AddMinutes(1), s_tripLength));
        await store.WriteAsync([new TopicTrip(revived, recently)]);
        await store.WriteAsync([new TopicTrip(endedRecently, recently)]);
        await store.EndExpiredAsync(new TripWindow(recently.AddMinutes(1), s_tripLength));
        await store.WriteAsync([new TopicTrip(neverEnded, longAgo.AddHours(-1))]);

        // Act
        await PurgeEndedBeforeAsync(cutoff);
        var remaining = await TopicsInTableAsync();

        // Assert
        await Assert.That(SqliteTrippedTopicStore.GetPurgeSql(_tableName)).Contains("@EndedBefore");
        await Assert.That(remaining).DoesNotContain(endedLongAgo.Value);
        await Assert.That(remaining).Contains(endedRecently.Value);
        await Assert.That(remaining).Contains(neverEnded.Value);
        await Assert.That(remaining).Contains(revived.Value);
    }

    private async Task PurgeEndedBeforeAsync(DateTimeOffset endedBefore)
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = SqliteTrippedTopicStore.GetPurgeSql(_tableName);
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@EndedBefore";
        parameter.DbType = DbType.Int64;
        parameter.Value = endedBefore.UtcTicks;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> TopicsInTableAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Topic FROM \"{_tableName}\"";
        await using var reader = await command.ExecuteReaderAsync();
        var topics = new List<string>();
        while (await reader.ReadAsync()) topics.Add(reader.GetString(0));
        return topics;
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

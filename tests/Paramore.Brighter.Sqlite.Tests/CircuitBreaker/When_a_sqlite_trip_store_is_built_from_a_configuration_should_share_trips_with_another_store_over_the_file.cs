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
public class SqliteTrippedTopicStoreConfigurationTests
{
    private const int WRITE_COUNT = 50;

    // Every write waits for the same file lock, so the default timeout is too short when many of them run at once
    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TripWindow s_window = new(s_stamp.AddMinutes(1), TimeSpan.FromHours(1));

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_config_{Guid.NewGuid():N}.db");
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private string ConnectionString => $"Data Source={_databasePath};Pooling=False";

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        var provider = new SqliteConnectionProvider(new RelationalDatabaseConfiguration(ConnectionString));
        await using var connection = await provider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;");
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
    public async Task When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file()
    {
        // Arrange
        var first = new SqliteTrippedTopicStore(new RelationalDatabaseConfiguration(ConnectionString), _tableName, s_commandTimeout);
        var second = new SqliteTrippedTopicStore(new RelationalDatabaseConfiguration(ConnectionString), _tableName, s_commandTimeout);
        var firstTopic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var secondTopic = new RoutingKey($"payments-{Uuid.NewAsString()}");
        var topics = Enumerable.Range(0, WRITE_COUNT).Select(i => new RoutingKey($"topic-{i}-{Uuid.NewAsString()}")).ToArray();

        // Act
        await first.WriteAsync([new TopicTrip(firstTopic, s_stamp)]);
        await second.WriteAsync([new TopicTrip(secondTopic, s_stamp)]);
        var readBySecond = await second.ReadLiveAsync(s_window);
        var readByFirst = await first.ReadLiveAsync(s_window);

        var older = topics.Select(topic => new TopicTrip(topic, s_stamp.AddSeconds(1))).ToArray();
        var latest = topics.Select(topic => new TopicTrip(topic, s_stamp.AddSeconds(2))).ToArray();
        await Task.WhenAll(older.Select((trip, i) => (i % 2 == 0 ? first : second).WriteAsync([trip])));
        await Task.WhenAll(latest.Select((trip, i) => (i % 2 == 0 ? second : first).WriteAsync([trip])));
        var stored = (await first.ReadLiveAsync(s_window)).Where(trip => topics.Contains(trip.Topic)).ToArray();

        // Assert
        await Assert.That(readBySecond).Contains(trip => trip.Topic == firstTopic);
        await Assert.That(readByFirst).Contains(trip => trip.Topic == secondTopic);
        await Assert.That(stored.Length).IsEqualTo(WRITE_COUNT);
        foreach (var trip in stored)
        {
            await Assert.That(trip.TripTime).IsEqualTo(s_stamp.AddSeconds(2));
        }
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

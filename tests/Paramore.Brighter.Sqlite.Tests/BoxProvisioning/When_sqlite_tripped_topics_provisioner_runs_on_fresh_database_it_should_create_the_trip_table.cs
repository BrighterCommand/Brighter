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

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.BoxProvisioning.Sqlite;
using Paramore.Brighter.Outbox.Sqlite;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Sqlite.Tests.BoxProvisioning;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicsProvisionerTests
{
    private const int TRIP_TABLE_VERSION = 1;
    private readonly string _tableName = $"test_trips_{Guid.NewGuid():N}";
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_trips_{Guid.NewGuid():N}.db");
    private readonly string _handCreatedPath = Path.Combine(Path.GetTempPath(), $"brighter_trips_hand_{Guid.NewGuid():N}.db");

    private string ConnectionString => $"DataSource=\"{_databasePath}\"";
    private string HandCreatedConnectionString => $"DataSource=\"{_handCreatedPath}\"";

    [Test]
    public async Task When_sqlite_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table()
    {
        //Arrange
        var provisioner = ProvisionerFor(enableWalMode: true);

        //Act
        await provisioner.ProvisionAsync();

        //Assert
        await Assert.That(provisioner).IsTypeOf<TrippedTopicsProvisioner>();
        await Assert.That(provisioner.BoxType).IsEqualTo(BoxType.TrippedTopics);
        await Assert.That(provisioner.BoxTableName.Value).IsEqualTo(_tableName);
        await Assert.That(Scalar(ConnectionString, $"SELECT COUNT(1) FROM sqlite_master WHERE type='table' AND name='{_tableName}'")).IsEqualTo(1);
        await Assert.That(Scalar(ConnectionString, $"SELECT COUNT(1) FROM sqlite_master WHERE type='index' AND name='idx_{_tableName}_EndedAt_TripTime'")).IsEqualTo(1);
        await Assert.That(ColumnsOf(ConnectionString)).IsEquivalentTo(["EndedAt:INTEGER:0:0", "PriorTripTime:INTEGER:0:0", "Topic:TEXT:1:1", "TripTime:INTEGER:1:0"], CollectionOrdering.Matching);
        await Assert.That(HistoryRowCount()).IsEqualTo(1);
    }

    [Test]
    public async Task When_sqlite_tripped_topics_provisioner_runs_twice_it_should_be_idempotent()
    {
        //Arrange
        var provisioner = ProvisionerFor(enableWalMode: true);
        await provisioner.ProvisionAsync();

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => provisioner.ProvisionAsync());

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(Scalar(ConnectionString, $"SELECT COUNT(1) FROM sqlite_master WHERE type='table' AND name='{_tableName}'")).IsEqualTo(1);
        await Assert.That(HistoryRowCount()).IsEqualTo(1);
    }

    [Test]
    public async Task When_sqlite_tripped_topics_provisioner_runs_it_should_match_the_ddl_run_by_hand()
    {
        //Arrange
        Configuration.CreateTable(HandCreatedConnectionString, SqliteTrippedTopicStore.GetDDL(_tableName));
        var provisioner = ProvisionerFor(enableWalMode: true);

        //Act
        await provisioner.ProvisionAsync();

        //Assert
        await Assert.That(ColumnsOf(ConnectionString)).IsEquivalentTo(ColumnsOf(HandCreatedConnectionString), CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_sqlite_tripped_topics_provisioner_is_registered_without_wal_mode_it_should_leave_the_journal_mode_alone()
    {
        //Arrange
        await using (var connection = new SqliteConnection(ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=DELETE";
            await command.ExecuteNonQueryAsync();
        }
        var provisioner = ProvisionerFor(enableWalMode: false);

        //Act
        await provisioner.ProvisionAsync();

        //Assert
        await Assert.That(await JournalModeAsync()).IsEqualTo("delete");
    }

    private IAmABoxProvisioner ProvisionerFor(bool enableWalMode)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new RelationalDatabaseConfiguration(ConnectionString);

        new StubBrighterBuilder(services).UseBoxProvisioning(options =>
            options.AddSqliteTrippedTopics(configuration, _tableName, enableWalMode));

        return services.BuildServiceProvider().GetServices<IAmABoxProvisioner>().Single();
    }

    private List<string> ColumnsOf(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name || ':' || type || ':' || \"notnull\" || ':' || pk FROM pragma_table_info('{_tableName}') ORDER BY name";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(0));
        return columns;
    }

    private int HistoryRowCount() => Scalar(ConnectionString, $@"
SELECT COUNT(1) FROM [__BrighterMigrationHistory]
WHERE [BoxTableName] = '{_tableName}' AND [MigrationVersion] = {TRIP_TABLE_VERSION}");

    private async Task<string?> JournalModeAsync()
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static int Scalar(string connectionString, string sql)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _databasePath, _handCreatedPath })
        {
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                try { File.Delete(path + suffix); }
                catch (IOException) { }
            }
        }

        return Task.CompletedTask;
    }
}

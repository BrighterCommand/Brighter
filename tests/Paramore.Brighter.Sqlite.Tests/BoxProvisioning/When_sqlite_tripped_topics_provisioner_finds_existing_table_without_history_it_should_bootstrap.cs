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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.BoxProvisioning.Sqlite;
using Paramore.Brighter.Outbox.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.BoxProvisioning;

[Property("Category", "Sqlite")]
public class SqliteTrippedTopicsProvisionerBootstrapTests
{
    private readonly string _tableName = $"test_trips_{Guid.NewGuid():N}";
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"brighter_trips_boot_{Guid.NewGuid():N}.db");

    private string ConnectionString => $"DataSource=\"{_databasePath}\"";

    [Test]
    public async Task When_sqlite_tripped_topics_provisioner_finds_existing_table_without_history_it_should_bootstrap()
    {
        //Arrange
        Configuration.CreateTable(ConnectionString, SqliteTrippedTopicStore.GetDDL(_tableName));
        var columnsBefore = ColumnsOf();
        var provisioner = ProvisionerFor();

        //Act
        await provisioner.ProvisionAsync();

        //Assert
        await Assert.That(Scalar($"SELECT COUNT(1) FROM [__BrighterMigrationHistory] WHERE [BoxTableName] = '{_tableName}' AND [MigrationVersion] = 1")).IsEqualTo(1);
        await Assert.That(ColumnsOf()).IsEqualTo(columnsBefore);
        await Assert.That(new SqliteBoxDetectionHelper().DiscriminatorFor(BoxType.TrippedTopics)).IsEqualTo("TripTime");
    }

    private IAmABoxProvisioner ProvisionerFor()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new RelationalDatabaseConfiguration(ConnectionString);

        new StubBrighterBuilder(services).UseBoxProvisioning(options =>
            options.AddSqliteTrippedTopics(configuration, _tableName, true));

        return services.BuildServiceProvider().GetServices<IAmABoxProvisioner>().Single();
    }

    private string ColumnsOf()
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT group_concat(name || ':' || type || ':' || \"notnull\" || ':' || pk) FROM (SELECT * FROM pragma_table_info('{_tableName}') ORDER BY name)";
        return Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
    }

    private int Scalar(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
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
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try { File.Delete(_databasePath + suffix); }
            catch (IOException) { }
        }

        return Task.CompletedTask;
    }
}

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

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS
OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.Api.Gax;
using Google.Cloud.Spanner.Data;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.BoxProvisioning.Spanner;
using Paramore.Brighter.Outbox.Spanner;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Gcp.Tests.Spanner.BoxProvisioning;

[Property("Category", "Spanner")]
[NotInParallel("Spanner")]
public class SpannerTrippedTopicsProvisionerTests
{
    private readonly string _tableName = $"test_trips_{Guid.NewGuid():N}";
    private readonly string _handCreatedTableName = $"test_trips_hand_{Guid.NewGuid():N}";

    [Test]
    public async Task When_spanner_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table()
    {
        //Arrange
        var provisioner = ProvisionerFor();

        //Act
        await provisioner.ProvisionAsync();

        //Assert
        await Assert.That(provisioner).IsTypeOf<TrippedTopicsProvisioner>();
        await Assert.That(provisioner.BoxType).IsEqualTo(BoxType.TrippedTopics);
        await Assert.That(provisioner.BoxTableName.Value).IsEqualTo(_tableName);
        await Assert.That(await ColumnsOfAsync(_tableName)).IsEquivalentTo(["EndedAt:TIMESTAMP:YES", "PriorTripTime:TIMESTAMP:YES", "Topic:STRING(255):NO", "TripTime:TIMESTAMP:NO"], CollectionOrdering.Matching);
        await Assert.That(await IndexesOfAsync(_tableName)).IsEquivalentTo([$"idx_{_tableName}_EndedAt_TripTime:EndedAt,TripTime"], CollectionOrdering.Matching);
        await Assert.That(await HistoryRowCountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task When_spanner_tripped_topics_provisioner_runs_twice_it_should_be_idempotent()
    {
        //Arrange
        var provisioner = ProvisionerFor();
        await provisioner.ProvisionAsync();
        var columns = await ColumnsOfAsync(_tableName);
        var indexes = await IndexesOfAsync(_tableName);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => provisioner.ProvisionAsync());

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(await ColumnsOfAsync(_tableName)).IsEquivalentTo(columns, CollectionOrdering.Matching);
        await Assert.That(await IndexesOfAsync(_tableName)).IsEquivalentTo(indexes, CollectionOrdering.Matching);
        await Assert.That(await HistoryRowCountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task When_spanner_tripped_topics_provisioner_is_compared_with_ddl_run_by_hand_it_should_match()
    {
        //Arrange
        await ProvisionerFor().ProvisionAsync();

        //Act
        await ExecuteDdlAsync(SpannerTrippedTopicStore.GetDDL(_handCreatedTableName));
        await ExecuteDdlAsync(SpannerTrippedTopicStore.GetIndexDDL(_handCreatedTableName));

        //Assert
        await Assert.That(await ColumnsOfAsync(_handCreatedTableName)).IsEquivalentTo(await ColumnsOfAsync(_tableName), CollectionOrdering.Matching);
        await Assert.That((await IndexesOfAsync(_handCreatedTableName)).Select(index => index.Replace(_handCreatedTableName, "TABLE"))).IsEquivalentTo((await IndexesOfAsync(_tableName)).Select(index => index.Replace(_tableName, "TABLE")), CollectionOrdering.Matching);
    }

    private IAmABoxProvisioner ProvisionerFor()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new RelationalDatabaseConfiguration(Const.ConnectionString);

        new StubBrighterBuilder(services).UseBoxProvisioning(options =>
            options.AddSpannerTrippedTopics(configuration, _tableName));

        return services.BuildServiceProvider().GetServices<IAmABoxProvisioner>().Single();
    }

    private async Task<List<string>> ColumnsOfAsync(string tableName)
    {
        using var connection = await OpenConnectionAsync();
        using var command = connection.CreateSelectCommand(
            "SELECT COLUMN_NAME, SPANNER_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @TableName ORDER BY COLUMN_NAME",
            new SpannerParameterCollection { { "TableName", SpannerDbType.String, tableName } });
        using var reader = await command.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync())
            columns.Add($"{reader.GetString(0)}:{reader.GetString(1)}:{reader.GetString(2)}");
        return columns;
    }

    private async Task<List<string>> IndexesOfAsync(string tableName)
    {
        using var connection = await OpenConnectionAsync();
        using var command = connection.CreateSelectCommand(
            @"SELECT INDEX_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.INDEX_COLUMNS
WHERE TABLE_NAME = @TableName AND INDEX_TYPE = 'INDEX' AND ORDINAL_POSITION IS NOT NULL
ORDER BY INDEX_NAME, ORDINAL_POSITION",
            new SpannerParameterCollection { { "TableName", SpannerDbType.String, tableName } });
        using var reader = await command.ExecuteReaderAsync();
        var columnsByIndex = new Dictionary<string, List<string>>();
        while (await reader.ReadAsync())
        {
            var indexName = reader.GetString(0);
            if (!columnsByIndex.TryGetValue(indexName, out var indexColumns))
                columnsByIndex[indexName] = indexColumns = [];
            indexColumns.Add(reader.GetString(1));
        }
        return columnsByIndex.Select(pair => $"{pair.Key}:{string.Join(",", pair.Value)}").ToList();
    }

    private async Task<long> HistoryRowCountAsync()
    {
        using var connection = await OpenConnectionAsync();
        using var command = connection.CreateSelectCommand(
            "SELECT COUNT(1) FROM `BrighterMigrationHistory` WHERE `BoxTableName` = @BoxTableName AND `MigrationVersion` = 1",
            new SpannerParameterCollection { { "BoxTableName", SpannerDbType.String, _tableName } });
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteDdlAsync(string ddl)
    {
        using var connection = await OpenConnectionAsync();
        await connection.CreateDdlCommand(ddl).ExecuteNonQueryAsync();
    }

    private static async Task<SpannerConnection> OpenConnectionAsync()
    {
        var builder = new SpannerConnectionStringBuilder(Const.ConnectionString)
        {
            EmulatorDetection = EmulatorDetection.EmulatorOrProduction
        };
        var connection = new SpannerConnection(builder);
        await connection.OpenAsync();
        return connection;
    }

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public async Task DisposeAsync()
    {
        foreach (var tableName in new[] { _tableName, _handCreatedTableName })
        {
            try
            {
                using var connection = await OpenConnectionAsync();
                await connection.CreateDdlCommand($"DROP INDEX IF EXISTS `idx_{tableName}_EndedAt_TripTime`").ExecuteNonQueryAsync();
                await connection.CreateDdlCommand($"DROP TABLE IF EXISTS `{tableName}`").ExecuteNonQueryAsync();
            }
            catch { }
        }

        try
        {
            using var connection = await OpenConnectionAsync();
            using var command = connection.CreateDmlCommand(
                "DELETE FROM `BrighterMigrationHistory` WHERE `BoxTableName` = @BoxTableName",
                new SpannerParameterCollection { { "BoxTableName", SpannerDbType.String, _tableName } });
            await command.ExecuteNonQueryAsync();
        }
        catch { }
    }
}

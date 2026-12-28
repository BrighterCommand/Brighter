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
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Paramore.Brighter.BoxProvisioning.MsSql;

namespace Paramore.Brighter.MSSQL.Tests.BoxProvisioning;

/// <summary>
/// Every <see cref="MsSqlBoxDetectionHelper"/> query treats a null schema as <c>dbo</c>
/// (ADR 0058 §A.1).
/// </summary>
public class MsSqlDetectionHelperNullSchemaTests
{
    private readonly string _connectionString = Configuration.DefaultConnectingString;
    private readonly List<string> _tablesToCleanup = [];

    [Test]
    public async Task When_mssql_detection_helper_receives_null_schema_name_it_should_substitute_dbo()
    {
        // Arrange
        Configuration.EnsureDatabaseExists(_connectionString);
        var tableName = TrackTable($"nullschema_{Guid.NewGuid():N}");
        Configuration.CreateTable(_connectionString,
            $"CREATE TABLE [dbo].[{tableName}] ([Id] BIGINT NOT NULL IDENTITY, [HeaderBag] NVARCHAR(MAX) NULL, PRIMARY KEY ([Id]));");

        EnsureHistoryTable();
        SeedHistoryRow(tableName, schemaName: "dbo", migrationVersion: 3);

        var helper = new MsSqlBoxDetectionHelper();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        // Act + Assert
        var existsWithDbo = await helper.DoesTableExistAsync(connection, tableName, "dbo");
        var existsWithNull = await helper.DoesTableExistAsync(connection, tableName, schemaName: null);
        await Assert.That(existsWithDbo).IsTrue();
        await Assert.That(existsWithNull).IsTrue();

        var historyWithDbo = await helper.DoesHistoryExistAsync(connection, tableName, "dbo", historySchema: null);
        var historyWithNull = await helper.DoesHistoryExistAsync(connection, tableName, schemaName: null, historySchema: null);
        await Assert.That(historyWithDbo).IsTrue();
        await Assert.That(historyWithNull).IsTrue();

        var maxWithDbo = await helper.GetMaxVersionAsync(connection, tableName, "dbo", historySchema: null);
        var maxWithNull = await helper.GetMaxVersionAsync(connection, tableName, schemaName: null, historySchema: null);
        await Assert.That(maxWithDbo).IsEqualTo(3);
        await Assert.That(maxWithNull).IsEqualTo(3);

        var colsWithDbo = await helper.GetTableColumnsAsync(connection, tableName, "dbo");
        var colsWithNull = await helper.GetTableColumnsAsync(connection, tableName, schemaName: null);
        await Assert.That(colsWithDbo).Contains("HeaderBag");
        await Assert.That(colsWithNull).Contains("HeaderBag");
    }

    private string TrackTable(string tableName)
    {
        _tablesToCleanup.Add(tableName);
        return tableName;
    }

    private void EnsureHistoryTable()
    {
        using var connection = new SqlConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        // The existence check is scoped to dbo: a history table in another schema must not stop the
        // shared dbo table being created. The 2714 swallow covers two test processes racing to create it.
        command.CommandText = @"
SET XACT_ABORT OFF;
IF OBJECT_ID(N'[dbo].[__BrighterMigrationHistory]', N'U') IS NULL
BEGIN
    BEGIN TRY
        CREATE TABLE [dbo].[__BrighterMigrationHistory] (
            [MigrationVersion] INT NOT NULL,
            [SchemaName] VARCHAR(256) NOT NULL DEFAULT 'dbo',
            [BoxTableName] VARCHAR(256) NOT NULL,
            [Description] NVARCHAR(512) NOT NULL,
            [AppliedAt] DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
            CONSTRAINT PK_BrighterMigrationHistory
                PRIMARY KEY ([SchemaName], [BoxTableName], [MigrationVersion])
        );
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() <> 2714 THROW;
    END CATCH
END";
        command.ExecuteNonQuery();
    }

    private void SeedHistoryRow(string boxTableName, string schemaName, int migrationVersion)
    {
        using var connection = new SqlConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
INSERT INTO [dbo].[__BrighterMigrationHistory] ([MigrationVersion], [SchemaName], [BoxTableName], [Description])
VALUES (@MigrationVersion, @SchemaName, @BoxTableName, @Description)";
        command.Parameters.AddWithValue("@MigrationVersion", migrationVersion);
        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@BoxTableName", boxTableName);
        command.Parameters.AddWithValue("@Description", "spec 0028 phase 2.1 null-substitution test");
        command.ExecuteNonQuery();
    }

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public async Task DisposeAsync()
    {
        try
        {
            using var connection = new SqlConnection(_connectionString);
            connection.Open();

            foreach (var tableName in _tablesToCleanup)
            {
                using var dropTable = connection.CreateCommand();
                dropTable.CommandText = $"DROP TABLE IF EXISTS [dbo].[{tableName}]";
                dropTable.ExecuteNonQuery();

                // Delete only the rows this test seeded: another test process may be using the
                // shared dbo history table for its own nullschema_ table at the same time.
                using var deleteHistory = connection.CreateCommand();
                deleteHistory.CommandText = @"
IF OBJECT_ID(N'[dbo].[__BrighterMigrationHistory]', N'U') IS NOT NULL
    DELETE FROM [dbo].[__BrighterMigrationHistory] WHERE [BoxTableName] = @BoxTableName";
                deleteHistory.Parameters.AddWithValue("@BoxTableName", tableName);
                deleteHistory.ExecuteNonQuery();
            }
        }
        catch
        {
            // Best effort cleanup
        }
        await Task.CompletedTask;
    }
}

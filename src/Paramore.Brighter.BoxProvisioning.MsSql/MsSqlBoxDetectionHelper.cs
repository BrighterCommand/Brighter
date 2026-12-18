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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Paramore.Brighter.BoxProvisioning.MsSql;

/// <summary>
/// Shared MSSQL detection queries used by the box provisioners (pre-lock) and the migration
/// runner (under lock). Each method accepts an optional <see cref="SqlTransaction"/> so the
/// runner can bind queries to its lock-bearing transaction; provisioners pass <c>null</c>.
/// </summary>
/// <remarks>
/// Stateless service; safe to register as a DI singleton.
/// </remarks>
public class MsSqlBoxDetectionHelper :
    IAmAVersionDetectingMigrationHelper<SqlConnection, SqlTransaction>
{
    private const string DefaultSchemaName = "dbo";

    // Null means the Global default, "dbo". Validated because a schema cannot be a bind parameter,
    // so it is inlined into the SQL.
    private static string ValidatedHistorySchema(string? historySchema)
    {
        var historyTableSchema = historySchema ?? DefaultSchemaName;
        Identifiers.AssertSafe(historyTableSchema, nameof(historySchema));
        return historyTableSchema;
    }

    /// <summary>
    /// Returns true if a table with the given name exists in the given schema.
    /// </summary>
    /// <param name="schemaName">Optional. Null is substituted with <c>"dbo"</c>.</param>
    public async Task<bool> DoesTableExistAsync(
        SqlConnection connection, string tableName, string? schemaName,
        CancellationToken cancellationToken = default,
        SqlTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        if (transaction != null) command.Transaction = transaction;
        // Scanning the catalog here can deadlock with concurrent DDL on unrelated box tables.
        command.CommandText = @"
SELECT CASE WHEN OBJECT_ID(QUOTENAME(@SchemaName) + N'.' + QUOTENAME(@TableName), N'U') IS NULL THEN 0 ELSE 1 END";
        command.Parameters.AddWithValue("@TableName", tableName);
        command.Parameters.AddWithValue("@SchemaName", schemaName ?? DefaultSchemaName);

        var raw = await command.ExecuteScalarAsync(cancellationToken);
        return raw is int exists
            ? exists == 1
            : throw new InvalidOperationException(
                $"DoesTableExistAsync: Table lookup for '{schemaName ?? DefaultSchemaName}.{tableName}' returned null.");
    }

    /// <summary>
    /// Returns true if the migration history table exists and has at least one row for the
    /// given box table.
    /// </summary>
    /// <param name="schemaName">Optional. The box-table schema used to filter history rows. Null
    /// is substituted with <c>"dbo"</c>.</param>
    /// <param name="historySchema">Optional. The physical schema holding the history table; null
    /// resolves to <c>"dbo"</c>, the Global default. Drives the history-table existence probe.</param>
    public async Task<bool> DoesHistoryExistAsync(
        SqlConnection connection, string tableName, string? schemaName, string? historySchema,
        CancellationToken cancellationToken = default,
        SqlTransaction? transaction = null)
    {
        var historyTableExists = await DoesTableExistAsync(
            connection, "__BrighterMigrationHistory", historySchema, cancellationToken, transaction);
        if (!historyTableExists)
            return false;

        var historyTableSchema = ValidatedHistorySchema(historySchema);
        using var command = connection.CreateCommand();
        if (transaction != null) command.Transaction = transaction;
        command.CommandText = $@"
SELECT COUNT(1) FROM [{historyTableSchema}].[__BrighterMigrationHistory]
WHERE [BoxTableName] = @BoxTableName AND [SchemaName] = @SchemaName";
        command.Parameters.AddWithValue("@BoxTableName", tableName);
        command.Parameters.AddWithValue("@SchemaName", schemaName ?? DefaultSchemaName);

        var raw = await command.ExecuteScalarAsync(cancellationToken);
        var count = raw is int i
            ? i
            : throw new InvalidOperationException(
                $"DoesHistoryExistAsync: COUNT(1) over __BrighterMigrationHistory for '{schemaName ?? DefaultSchemaName}.{tableName}' returned null.");
        return count > 0;
    }

    /// <summary>
    /// Returns the highest migration version recorded in history for the given box table,
    /// or 0 if no rows exist.
    /// </summary>
    /// <param name="schemaName">Optional. The box-table schema used to filter history rows. Null
    /// is substituted with <c>"dbo"</c>.</param>
    /// <param name="historySchema">Optional. The physical schema holding the history table; null
    /// resolves to <c>"dbo"</c>, the Global default.</param>
    public async Task<int> GetMaxVersionAsync(
        SqlConnection connection, string tableName, string? schemaName, string? historySchema,
        CancellationToken cancellationToken = default,
        SqlTransaction? transaction = null)
    {
        var historyTableSchema = ValidatedHistorySchema(historySchema);
        using var command = connection.CreateCommand();
        if (transaction != null) command.Transaction = transaction;
        command.CommandText = $@"
SELECT ISNULL(MAX([MigrationVersion]), 0) FROM [{historyTableSchema}].[__BrighterMigrationHistory]
WHERE [BoxTableName] = @BoxTableName AND [SchemaName] = @SchemaName";
        command.Parameters.AddWithValue("@BoxTableName", tableName);
        command.Parameters.AddWithValue("@SchemaName", schemaName ?? DefaultSchemaName);

        var raw = await command.ExecuteScalarAsync(cancellationToken);
        return raw is int i
            ? i
            : throw new InvalidOperationException(
                $"GetMaxVersionAsync: ISNULL(MAX([MigrationVersion]), 0) for '{schemaName ?? DefaultSchemaName}.{tableName}' returned null.");
    }

    /// <summary>
    /// Reads the column name set for the given table from <c>INFORMATION_SCHEMA.COLUMNS</c>,
    /// case-insensitively.
    /// </summary>
    /// <param name="schemaName">Optional. Null is substituted with <c>"dbo"</c>.</param>
    public async Task<IReadOnlyCollection<string>> GetTableColumnsAsync(
        SqlConnection connection, string tableName, string? schemaName,
        CancellationToken cancellationToken = default,
        SqlTransaction? transaction = null)
    {
        return await GetTableColumnsAsHashSetAsync(
            connection, tableName, schemaName, cancellationToken, transaction);
    }

    /// <summary>
    /// Detects the current logical schema version of a box table by inspecting its columns and MessageId uniqueness.
    /// Returns one of three values per ADR 0057 §3:
    /// <list type="bullet">
    ///   <item><description><c>-1</c> when the discriminator column is absent (the table is not a Brighter box).</description></item>
    ///   <item><description><c>0</c> when the discriminator is present but the V1 column set is incomplete (unknown schema).</description></item>
    ///   <item><description><c>V &gt;= 1</c> for the highest version whose cumulative columns are present, with MessageId uniqueness required for outbox V9.</description></item>
    /// </list>
    /// </summary>
    /// <param name="boxType">Selects the discriminator: <c>HeaderBag</c> for outbox, <c>CommandBody</c> for inbox.</param>
    /// <param name="schemaName">Optional. Null is substituted with <c>"dbo"</c>.</param>
    public async Task<int> DetectCurrentVersionAsync(
        SqlConnection connection, string tableName, string? schemaName,
        BoxType boxType, IReadOnlyList<IAmABoxMigration> migrations,
        CancellationToken cancellationToken = default,
        SqlTransaction? transaction = null)
    {
        var actualColumns = await GetTableColumnsAsHashSetAsync(
            connection, tableName, schemaName, cancellationToken, transaction);

        var discriminator = DiscriminatorFor(boxType);
        if (!actualColumns.Contains(discriminator))
            return -1;

        if (migrations.Count == 0 || !actualColumns.IsSupersetOf(migrations[0].LogicalColumns))
            return 0;

        var matched = migrations[0].Version;
        for (var i = 1; i < migrations.Count; i++)
        {
            if (!actualColumns.IsSupersetOf(migrations[i].LogicalColumns))
                break;
            if (boxType == BoxType.Outbox && migrations[i].Version == MsSqlOutboxMigrationCatalog.MESSAGE_ID_UNIQUENESS_VERSION
                && !await HasMessageIdIndexAsync(connection, tableName, schemaName, cancellationToken, transaction))
                break;
            matched = migrations[i].Version;
        }
        return matched;
    }

    private static async Task<bool> HasMessageIdIndexAsync(
        SqlConnection connection, string tableName, string? schemaName,
        CancellationToken cancellationToken, SqlTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var query = MsSqlOutboxMigrationCatalog.MessageIdIndexQuery(
            "OBJECT_ID(QUOTENAME(@SchemaName) + '.' + QUOTENAME(@TableName))");
        command.CommandText = $"SELECT CASE WHEN EXISTS ({query}) THEN 1 ELSE 0 END";
        command.Parameters.AddWithValue("@SchemaName", schemaName ?? DefaultSchemaName);
        command.Parameters.AddWithValue("@TableName", tableName);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))! == 1;
    }

    /// <summary>
    /// The discriminator column that distinguishes a Brighter outbox/inbox table from any
    /// other table that happens to share its name.
    /// </summary>
    public string DiscriminatorFor(BoxType boxType) => boxType switch
    {
        BoxType.Outbox => "HeaderBag",
        BoxType.Inbox => "CommandBody",
        BoxType.TrippedTopics => "TripTime",
        _ => throw new ArgumentOutOfRangeException(nameof(boxType), boxType, "Unknown BoxType")
    };

    internal async Task<HashSet<string>> GetTableColumnsAsHashSetAsync(
        SqlConnection connection, string tableName, string? schemaName,
        CancellationToken cancellationToken,
        SqlTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        if (transaction != null) command.Transaction = transaction;
        command.CommandText = @"
SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME = @TableName AND TABLE_SCHEMA = @SchemaName";
        command.Parameters.AddWithValue("@TableName", tableName);
        command.Parameters.AddWithValue("@SchemaName", schemaName ?? DefaultSchemaName);

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }
        return columns;
    }
}

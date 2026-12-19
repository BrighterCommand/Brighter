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
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;
using Paramore.Brighter.Sqlite.Tests.CircuitBreaker.TrippedTopics;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

public sealed class SqliteTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private static readonly TimeSpan s_heldCommandTimeout = TimeSpan.FromSeconds(30);

    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly string _databasePath = DatabasePath("trips");
    private readonly SqliteConnectionProvider _connectionProvider;

    public SqliteTrippedTopicStoreProvider()
    {
        _connectionProvider = ConnectionProviderFor(_databasePath);
    }

    public async Task<IAmATrippedTopicStore> CreateStoreAsync()
    {
        await ExecuteAsync(_connectionProvider, SqliteTrippedTopicStore.GetDDL(_tableName));
        return new SqliteTrippedTopicStore(_connectionProvider, _tableName);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new SqliteTrippedTopicStore(_connectionProvider, _tableName);

    public async Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter)
    {
        await ExecuteAsync(_connectionProvider, SqliteTrippedTopicStore.GetDDL(_tableName));
        return new SqliteTrippedTopicStore(new RecordingConnectionProvider(_connectionProvider, counter), _tableName);
    }

    public async Task<int> CountRowsAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{_tableName}\"";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var heldPath = DatabasePath("held");
        var heldTableName = $"trips_held_{Guid.NewGuid():N}";
        var heldProvider = ConnectionProviderFor(heldPath);
        await ExecuteAsync(heldProvider, SqliteTrippedTopicStore.GetDDL(heldTableName));

        var holder = await heldProvider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(holder, "BEGIN IMMEDIATE");

        var counter = new TrippedTopicStoreOperationCounter();
        var store = new SqliteTrippedTopicStore(
            new RecordingConnectionProvider(heldProvider, counter), heldTableName, commandTimeout: s_heldCommandTimeout);

        return new TrippedTopicStoreCancellationSetup(
            store,
            storeHeld: true,
            release: async () =>
            {
                try
                {
                    await ExecuteAsync(holder, "ROLLBACK");
                }
                finally
                {
                    await holder.DisposeAsync();
                    DeleteDatabase(heldPath);
                }
            },
            counter,
            clientCancellationException: typeof(SqliteException),
            holdFor);
    }

    public Task DeleteStoreAsync()
    {
        DeleteDatabase(_databasePath);
        return Task.CompletedTask;
    }

    private static string DatabasePath(string purpose) =>
        Path.Combine(Path.GetTempPath(), $"brighter_sqlite_{purpose}_{Guid.NewGuid():N}.db");

    private static SqliteConnectionProvider ConnectionProviderFor(string databasePath) =>
        new(new RelationalDatabaseConfiguration($"Data Source={databasePath};Pooling=False"));

    private static void DeleteDatabase(string databasePath)
    {
        try
        {
            SqliteConnection.ClearAllPools();
            File.Delete(databasePath);
        }
        catch (Exception)
        {
        }
    }

    private static async Task ExecuteAsync(IAmARelationalDbConnectionProvider provider, string sql)
    {
        await using var connection = await provider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(connection, sql);
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

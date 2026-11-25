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
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.PostgreSql;
using Paramore.Brighter.PostgresSQL.Tests.CircuitBreaker.TrippedTopics;
using Paramore.Brighter.PostgreSql;

namespace Paramore.Brighter.PostgresSQL.Tests.CircuitBreaker;

public sealed class PostgresTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private static readonly TimeSpan s_heldCommandTimeout = TimeSpan.FromSeconds(30);

    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly PostgreSqlConnectionProvider _connectionProvider;

    public PostgresTrippedTopicStoreProvider()
    {
        new PostgresSqlTestHelper().SetupDatabase();
        _connectionProvider = new PostgreSqlConnectionProvider(
            new RelationalDatabaseConfiguration(PostgreSqlSettings.TestsBrighterConnectionString));
    }

    public async Task<IAmATrippedTopicStore> CreateStoreAsync()
    {
        await ExecuteAsync(_connectionProvider, PostgreSqlTrippedTopicStore.GetDDL(_tableName));
        return new PostgreSqlTrippedTopicStore(_connectionProvider, _tableName);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new PostgreSqlTrippedTopicStore(_connectionProvider, _tableName);

    public async Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter)
    {
        await ExecuteAsync(_connectionProvider, PostgreSqlTrippedTopicStore.GetDDL(_tableName));
        return new PostgreSqlTrippedTopicStore(new RecordingConnectionProvider(_connectionProvider, counter), _tableName);
    }

    public async Task<int> CountRowsAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {PgIdentifier.Quote(_tableName)}";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var heldTableName = $"trips_held_{Guid.NewGuid():N}";
        await ExecuteAsync(_connectionProvider, PostgreSqlTrippedTopicStore.GetDDL(heldTableName));

        var holder = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        var transaction = await holder.BeginTransactionAsync();
        await ExecuteAsync(holder, transaction, $"LOCK TABLE {PgIdentifier.Quote(heldTableName)} IN ACCESS EXCLUSIVE MODE");

        var counter = new TrippedTopicStoreOperationCounter();
        var store = new PostgreSqlTrippedTopicStore(
            new RecordingConnectionProvider(_connectionProvider, counter), heldTableName, commandTimeout: s_heldCommandTimeout);

        return new TrippedTopicStoreCancellationSetup(
            store,
            storeHeld: true,
            release: async () =>
            {
                try
                {
                    await transaction.RollbackAsync();
                }
                finally
                {
                    await transaction.DisposeAsync();
                    await holder.DisposeAsync();
                    await ExecuteAsync(_connectionProvider, $"DROP TABLE IF EXISTS {PgIdentifier.Quote(heldTableName)}");
                }
            },
            counter,
            clientCancellationException: typeof(PostgresException),
            holdFor);
    }

    public async Task DeleteStoreAsync()
    {
        try
        {
            await ExecuteAsync(_connectionProvider, $"DROP TABLE IF EXISTS {PgIdentifier.Quote(_tableName)}");
        }
        catch (Exception)
        {
        }
    }

    private static async Task ExecuteAsync(IAmARelationalDbConnectionProvider provider, string sql)
    {
        await using var connection = await provider.GetConnectionAsync(CancellationToken.None);
        await ExecuteAsync(connection, null, sql);
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

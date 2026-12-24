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
using Microsoft.Data.SqlClient;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MSSQL.Tests.CircuitBreaker.TrippedTopics;
using Paramore.Brighter.MsSql;
using Paramore.Brighter.Outbox.MsSql;

namespace Paramore.Brighter.MSSQL.Tests.CircuitBreaker;

public sealed class MsSqlTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private static readonly TimeSpan s_heldCommandTimeout = TimeSpan.FromSeconds(30);

    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly MsSqlConnectionProvider _connectionProvider;

    public MsSqlTrippedTopicStoreProvider()
    {
        _connectionProvider = ConnectionProviderFor(_tableName);
    }

    public async Task<IAmATrippedTopicStore> CreateStoreAsync()
    {
        await ExecuteAsync(_connectionProvider, MsSqlTrippedTopicStore.GetDDL(_tableName));
        return new MsSqlTrippedTopicStore(_connectionProvider, _tableName);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new MsSqlTrippedTopicStore(_connectionProvider, _tableName);

    public async Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter)
    {
        await ExecuteAsync(_connectionProvider, MsSqlTrippedTopicStore.GetDDL(_tableName));
        return new MsSqlTrippedTopicStore(new RecordingConnectionProvider(_connectionProvider, counter), _tableName);
    }

    public async Task<int> CountRowsAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM [{_tableName}]";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var heldTableName = $"trips_held_{Guid.NewGuid():N}";
        var heldProvider = ConnectionProviderFor(heldTableName);
        await ExecuteAsync(heldProvider, MsSqlTrippedTopicStore.GetDDL(heldTableName));

        var holder = await heldProvider.GetConnectionAsync(CancellationToken.None);
        var transaction = await holder.BeginTransactionAsync();
        await ExecuteAsync(holder, transaction, $"SELECT TOP 1 * FROM [{heldTableName}] WITH (TABLOCKX, HOLDLOCK)");

        var counter = new TrippedTopicStoreOperationCounter();
        var store = new MsSqlTrippedTopicStore(
            new RecordingConnectionProvider(heldProvider, counter), heldTableName, commandTimeout: s_heldCommandTimeout);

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
                    await ExecuteAsync(heldProvider, $"DROP TABLE IF EXISTS [{heldTableName}]");
                }
            },
            counter,
            clientCancellationException: typeof(SqlException),
            holdFor);
    }

    public async Task DeleteStoreAsync()
    {
        try
        {
            await ExecuteAsync(_connectionProvider, $"DROP TABLE IF EXISTS [{_tableName}]");
        }
        catch (Exception)
        {
        }
    }

    private static MsSqlConnectionProvider ConnectionProviderFor(string tableName) =>
        new(new MsSqlTestHelper(tableName: tableName).OutboxConfiguration);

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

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
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.CircuitBreaker.Spanner.TrippedTopics;
using Paramore.Brighter.Outbox.Spanner;
using Paramore.Brighter.Spanner;

namespace Paramore.Brighter.Gcp.Tests.Spanner.CircuitBreaker;

public sealed class SpannerTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SpannerConnectionProvider _connectionProvider = new(new SpannerTestHelper().Configuration);

    public async Task<IAmATrippedTopicStore> CreateStoreAsync()
    {
        await CreateTableAsync();
        return new SpannerTrippedTopicStore(_connectionProvider, _tableName);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new SpannerTrippedTopicStore(_connectionProvider, _tableName);

    public async Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter)
    {
        await CreateTableAsync();
        return new SpannerTrippedTopicStore(new RecordingConnectionProvider(_connectionProvider, counter), _tableName);
    }

    public async Task<int> CountRowsAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM `{_tableName}`";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    /// <summary>
    /// Reports the backend as not held: held-backend cancellation on Spanner is not tested, because the emulator aborts a
    /// concurrent read-write transaction instead of blocking it; tracked issue to be opened by the owner.
    /// </summary>
    /// <param name="holdFor">How long a held backend would stay held; unused because the backend is not held.</param>
    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        await CreateTableAsync();
        var counter = new TrippedTopicStoreOperationCounter();
        var store = new SpannerTrippedTopicStore(new RecordingConnectionProvider(_connectionProvider, counter), _tableName);

        return new TrippedTopicStoreCancellationSetup(
            store,
            storeHeld: false,
            release: () => ValueTask.CompletedTask,
            counter);
    }

    public async Task DeleteStoreAsync()
    {
        try
        {
            await ExecuteAsync($"DROP INDEX IF EXISTS `idx_{_tableName}_EndedAt_TripTime`");
            await ExecuteAsync($"DROP TABLE IF EXISTS `{_tableName}`");
        }
        catch (Exception)
        {
        }
    }

    private async Task CreateTableAsync()
    {
        await ExecuteAsync(SpannerTrippedTopicStore.GetDDL(_tableName));
        await ExecuteAsync(SpannerTrippedTopicStore.GetIndexDDL(_tableName));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

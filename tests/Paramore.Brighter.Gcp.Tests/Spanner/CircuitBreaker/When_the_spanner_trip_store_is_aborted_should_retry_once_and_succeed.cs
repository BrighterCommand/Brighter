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
using Google.Cloud.Spanner.Data;
using Grpc.Core;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Outbox.Spanner;
using Paramore.Brighter.Spanner;

namespace Paramore.Brighter.Gcp.Tests.Spanner.CircuitBreaker;

[Property("Category", "Spanner")]
[NotInParallel("Spanner")]
public class SpannerTrippedTopicStoreAbortRetryTests
{
    private static readonly DateTimeOffset s_stamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string _tableName = $"trips_{Guid.NewGuid():N}";
    private readonly SpannerConnectionProvider _connectionProvider = new(new SpannerTestHelper().Configuration);

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await ExecuteAsync(SpannerTrippedTopicStore.GetDDL(_tableName));
        await ExecuteAsync(SpannerTrippedTopicStore.GetIndexDDL(_tableName));
    }

    [After(HookType.Test)]
    public async Task DisposeAsync()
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

    [Test]
    public async Task When_the_spanner_trip_store_is_aborted_should_retry_once_and_succeed()
    {
        // Arrange
        var provider = new AbortingConnectionProvider(_connectionProvider, Aborted, abortedConnections: 1);
        var store = new SpannerTrippedTopicStore(provider, _tableName);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");

        // Act
        var result = await Assert.That(await store.WriteAsync([new TopicTrip(topic, s_stamp)])).HasSingleItem();

        // Assert
        await Assert.That(result.Topic).IsEqualTo(topic);
        await Assert.That(result.StoredTripTime).IsEqualTo(s_stamp);
        await Assert.That(provider.Connections).IsEqualTo(2);
        await Assert.That(await CountRowsAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task When_the_spanner_trip_store_is_aborted_twice_should_throw_without_a_third_attempt()
    {
        // Arrange
        var provider = new AbortingConnectionProvider(_connectionProvider, Aborted, abortedConnections: 2);
        var store = new SpannerTrippedTopicStore(provider, _tableName);

        // Act
        var thrown = await Assert.That(() => store.WriteAsync([new TopicTrip(new RoutingKey($"orders-{Uuid.NewAsString()}"), s_stamp)])).ThrowsExactly<RpcException>();

        // Assert
        await Assert.That(thrown.StatusCode).IsEqualTo(StatusCode.Aborted);
        await Assert.That(provider.Connections).IsEqualTo(2);
        await Assert.That(await CountRowsAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task When_the_spanner_trip_store_meets_a_missing_table_should_throw_without_retrying()
    {
        // Arrange
        var provider = new AbortingConnectionProvider(_connectionProvider, Aborted, abortedConnections: 0);
        var store = new SpannerTrippedTopicStore(provider, $"missing_{Guid.NewGuid():N}");

        // Act
        var thrown = await TestExceptionRecorder.CaptureAsync(
            () => store.WriteAsync([new TopicTrip(new RoutingKey($"orders-{Uuid.NewAsString()}"), s_stamp)]));

        // Assert
        await Assert.That(thrown).IsNotNull();
        await Assert.That(thrown).IsNotTypeOf<RpcException>();
        await Assert.That(provider.Connections).IsEqualTo(1);
    }

    private static Exception Aborted() => new RpcException(new Status(StatusCode.Aborted, "Transaction was aborted"));

    private async Task<int> CountRowsAsync()
    {
        await using var connection = await _connectionProvider.GetConnectionAsync(CancellationToken.None);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM `{_tableName}`";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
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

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
using System.Threading.Tasks;
using Grpc.Core;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreWriteAbortRetryTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(1);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_trip_write_transaction_is_aborted_should_retry_it_once()
    {
        // Arrange
        var handler = new AbortingCommitHandler(abortedCommits: 1);
        var window = new TripWindow(s_now, s_tripTime);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var stamp = s_now - TimeSpan.FromSeconds(10);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var written = await store.WriteAsync([new TopicTrip(topic, stamp)]);

        // Assert
        var result = Assert.Single(written);
        Assert.Equal(topic, result.Topic);
        Assert.Null(result.PriorTripTime);
        Assert.Equal(stamp, result.StoredTripTime);
        Assert.Equal(2, handler.Commits);
        var live = Assert.Single(await (await _provider.CreateStoreAsync()).ReadLiveAsync(window));
        Assert.Equal(topic, live.Topic);
        Assert.Equal(stamp, live.TripTime);
    }

    [Fact]
    public async Task When_a_firestore_trip_write_transaction_is_aborted_twice_should_fail_and_store_nothing()
    {
        // Arrange
        var handler = new AbortingCommitHandler(abortedCommits: 2);
        var window = new TripWindow(s_now, s_tripTime);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var stamp = s_now - TimeSpan.FromSeconds(10);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var thrown = await Assert.ThrowsAsync<RpcException>(() => store.WriteAsync([new TopicTrip(topic, stamp)]));

        // Assert
        Assert.Equal(StatusCode.Aborted, thrown.StatusCode);
        Assert.Equal(2, handler.Commits);
        Assert.Empty(await (await _provider.CreateStoreAsync()).ReadLiveAsync(window));
    }
}

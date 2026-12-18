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
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreTripWriteBatchingTests : IAsyncLifetime
{
    private const int TopicCount = 501;
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(10);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_trip_write_holds_501_topics_should_commit_in_two_transactions()
    {
        // Arrange
        var handler = new AbortingCommitHandler(abortedCommits: 0);
        var store = _provider.CreateStoreOver(handler);
        var window = new TripWindow(s_now, s_tripTime);
        var stamp = s_now - TimeSpan.FromMinutes(1);
        var prefix = Uuid.NewAsString();
        var trips = Enumerable.Range(0, TopicCount)
            .Select(index => new TopicTrip(new RoutingKey($"orders-{prefix}-{index:D4}"), stamp))
            .ToList();

        // Act
        var results = await store.WriteAsync(trips);

        // Assert
        Assert.Equal(TopicCount, results.Count);
        Assert.Equal(2, handler.Commits);
        var live = await store.ReadLiveAsync(window);
        Assert.Equal(TopicCount, live.Count);
        Assert.All(live, trip => Assert.Equal(stamp, trip.TripTime));
    }

    [Fact]
    public async Task When_a_firestore_trip_write_of_501_topics_carries_earlier_stamps_should_change_none_of_them()
    {
        // Arrange
        var store = await _provider.CreateStoreAsync();
        var window = new TripWindow(s_now, s_tripTime);
        var stamp = s_now - TimeSpan.FromMinutes(1);
        var prefix = Uuid.NewAsString();
        var topics = Enumerable.Range(0, TopicCount).Select(index => new RoutingKey($"orders-{prefix}-{index:D4}")).ToList();
        await store.WriteAsync(topics.Select(topic => new TopicTrip(topic, stamp)).ToList());
        var earlier = topics.Select(topic => new TopicTrip(topic, stamp - TimeSpan.FromMinutes(5))).ToList();

        // Act
        var results = await store.WriteAsync(earlier);

        // Assert
        Assert.Equal(TopicCount, results.Count);
        Assert.All(results, result => Assert.Equal(stamp, result.StoredTripTime));
        var live = await store.ReadLiveAsync(window);
        Assert.Equal(TopicCount, live.Count);
        Assert.All(live, trip => Assert.Equal(stamp, trip.TripTime));
    }
}

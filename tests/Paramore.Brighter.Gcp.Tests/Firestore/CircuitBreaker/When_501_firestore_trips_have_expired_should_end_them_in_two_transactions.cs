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
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreEndExpiredBatchingTests
{
    private const int TopicCount = 501;
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(10);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_501_firestore_trips_have_expired_should_end_them_in_two_transactions()
    {
        // Arrange
        var seeder = await _provider.CreateStoreAsync();
        var stamp = s_now - TimeSpan.FromMinutes(20);
        var prefix = Uuid.NewAsString();
        var trips = Enumerable.Range(0, TopicCount)
            .Select(index => new TopicTrip(new RoutingKey($"orders-{prefix}-{index:D4}"), stamp))
            .ToList();
        foreach (var chunk in trips.Chunk(500))
            await seeder.WriteAsync(chunk);

        var counter = new TrippedTopicStoreOperationCounter();
        var store = await _provider.CreateCountingStoreAsync(counter);

        // Act
        var ended = await store.EndExpiredAsync(new TripWindow(s_now, s_tripTime));

        // Assert
        await Assert.That(ended.Count).IsEqualTo(TopicCount);
        await Assert.That(counter.Count).IsEqualTo(1 + 3 * 2);
        var stillUnmarked = await seeder.ReadLiveAsync(new TripWindow(s_now - TimeSpan.FromDays(1), s_tripTime));
        await Assert.That(stillUnmarked).IsEmpty();
        await Assert.That(await _provider.CountRowsAsync()).IsEqualTo(TopicCount);
    }

    [Test]
    public async Task When_no_firestore_trip_has_expired_should_cost_one_rpc()
    {
        // Arrange
        var seeder = await _provider.CreateStoreAsync();
        var stamp = s_now - TimeSpan.FromMinutes(1);
        await seeder.WriteAsync([new TopicTrip(new RoutingKey($"orders-{Uuid.NewAsString()}"), stamp)]);

        var counter = new TrippedTopicStoreOperationCounter();
        var store = await _provider.CreateCountingStoreAsync(counter);

        // Act
        var ended = await store.EndExpiredAsync(new TripWindow(s_now, s_tripTime));

        // Assert
        await Assert.That(ended).IsEmpty();
        await Assert.That(counter.Count).IsEqualTo(1);
    }
}

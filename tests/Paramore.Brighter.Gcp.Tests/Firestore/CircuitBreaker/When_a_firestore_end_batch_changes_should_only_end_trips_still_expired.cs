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
public sealed class FirestoreEndExpiredConflictTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TripWindow s_window = new(s_now, TimeSpan.FromMinutes(5));
    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_end_batch_changes_should_only_end_trips_still_expired()
    {
        // Arrange
        var seed = await _provider.CreateStoreAsync();
        var oldStamp = s_now.AddHours(-1);
        var unchanged = new TopicTrip(new RoutingKey("unchanged"), oldStamp);
        var renewed = new TopicTrip(new RoutingKey("renewed"), s_now);
        var stillExpired = new TopicTrip(new RoutingKey("still-expired"), s_window.Cutoff);
        await seed.WriteAsync([unchanged, new(renewed.Topic, oldStamp), new(stillExpired.Topic, oldStamp)]);

        var handler = new BeforeFirestoreCommitHandler(attempt => attempt == 1
            ? seed.WriteAsync([renewed, stillExpired])
            : Task.CompletedTask);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var ended = await store.EndExpiredAsync(s_window);

        // Assert
        Assert.Equal(2, ended.Count);
        Assert.Contains(unchanged, ended);
        Assert.Contains(stillExpired, ended);
        Assert.Equal(renewed, Assert.Single(await seed.ReadLiveAsync(s_window)));
        Assert.Empty(await seed.EndExpiredAsync(s_window));
    }

    [Fact]
    public async Task When_a_firestore_end_batch_keeps_changing_should_bound_the_retries()
    {
        // Arrange
        var seed = await _provider.CreateStoreAsync();
        var topic = new RoutingKey("orders");
        var oldStamp = s_now.AddHours(-1);
        await seed.WriteAsync([new TopicTrip(topic, oldStamp)]);

        const int maxAttempts = 5;
        var handler = new BeforeFirestoreCommitHandler(attempt => attempt <= maxAttempts
            ? seed.WriteAsync([new TopicTrip(topic, oldStamp.AddSeconds(attempt))])
            : Task.CompletedTask);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var failure = await Assert.ThrowsAsync<RpcException>(() => store.EndExpiredAsync(s_window));

        // Assert
        Assert.Equal(StatusCode.FailedPrecondition, failure.StatusCode);
        Assert.Equal(maxAttempts, handler.Commits);
        Assert.Equal(new TopicTrip(topic, oldStamp.AddSeconds(maxAttempts)), Assert.Single(await seed.EndExpiredAsync(s_window)));
    }
}

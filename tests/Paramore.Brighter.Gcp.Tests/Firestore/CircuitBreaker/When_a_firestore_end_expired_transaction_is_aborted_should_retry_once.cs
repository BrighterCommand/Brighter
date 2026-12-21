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
using Grpc.Core;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.TestDoubles;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreEndExpiredAbortRetryTests
{
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(1);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_firestore_end_expired_transaction_is_aborted_should_retry_it_once()
    {
        // Arrange
        var handler = new AbortingCommitHandler(abortedCommits: 1);
        var window = new TripWindow(s_now, s_tripTime);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var stamp = s_now - TimeSpan.FromMinutes(5);
        await (await _provider.CreateStoreAsync()).WriteAsync([new TopicTrip(topic, stamp)]);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var ended = await store.EndExpiredAsync(window);

        // Assert
        var trip = await Assert.That(ended).HasSingleItem();
        await Assert.That(trip.Topic).IsEqualTo(topic);
        await Assert.That(trip.TripTime).IsEqualTo(stamp);
        await Assert.That(handler.Commits).IsEqualTo(2);
        await Assert.That(await (await _provider.CreateStoreAsync()).EndExpiredAsync(window)).IsEmpty();
    }

    [Test]
    public async Task When_a_firestore_end_expired_transaction_is_aborted_twice_should_fail_and_leave_the_row_unmarked()
    {
        // Arrange
        var handler = new AbortingCommitHandler(abortedCommits: 2);
        var window = new TripWindow(s_now, s_tripTime);
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var stamp = s_now - TimeSpan.FromMinutes(5);
        await (await _provider.CreateStoreAsync()).WriteAsync([new TopicTrip(topic, stamp)]);
        var store = _provider.CreateStoreOver(handler);

        // Act
        var thrown = await Assert.That(() => store.EndExpiredAsync(window)).ThrowsExactly<RpcException>();

        // Assert
        await Assert.That(thrown.StatusCode).IsEqualTo(StatusCode.Aborted);
        await Assert.That(handler.Commits).IsEqualTo(2);
        var stillRunOut = await Assert.That(await (await _provider.CreateStoreAsync()).EndExpiredAsync(window)).HasSingleItem();
        await Assert.That(stillRunOut.Topic).IsEqualTo(topic);
    }
}

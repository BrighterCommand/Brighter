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
public sealed class FirestoreEndExpiredLostReplyTests : IAsyncLifetime
{
    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_end_commit_reply_is_lost_should_report_the_failure()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
        var window = new TripWindow(now, TimeSpan.FromMinutes(1));
        var seeder = await _provider.CreateStoreAsync();
        await seeder.WriteAsync([new TopicTrip(new RoutingKey("orders"), now.AddMinutes(-5))]);
        var handler = new LostCommitReplyHandler();
        var store = _provider.CreateStoreOver(handler);

        // Act
        var failure = await Assert.ThrowsAsync<RpcException>(() => store.EndExpiredAsync(window));

        // Assert
        Assert.Equal(StatusCode.Unavailable, failure.StatusCode);
        Assert.Equal(1, handler.Commits);
        Assert.Empty(await seeder.EndExpiredAsync(window));
    }
}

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
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.TestDoubles;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreCancelledReadRollbackTests
{
    private static readonly DateTimeOffset s_firstTrip = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_secondTrip = s_firstTrip.AddMinutes(1);
    private static readonly DateTimeOffset s_thirdTrip = s_firstTrip.AddMinutes(2);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_firestore_trip_write_is_cancelled_during_its_read_should_release_its_locks()
    {
        // Arrange
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        await (await _provider.CreateStoreAsync()).WriteAsync([new TopicTrip(topic, s_firstTrip)]);
        using var caller = new CancellationTokenSource();
        var store = _provider.CreateStoreOver(new CancelDuringReadHandler(caller));

        // Act
        await Assert.That(() => store.WriteAsync([new TopicTrip(topic, s_secondTrip)], caller.Token)).Throws<Exception>();

        // Assert
        var followUp = await Assert.That(await (await _provider.CreateStoreAsync()).WriteAsync([new TopicTrip(topic, s_thirdTrip)])).HasSingleItem();
        await Assert.That(followUp.PriorTripTime).IsEqualTo(s_firstTrip);
        await Assert.That(followUp.StoredTripTime).IsEqualTo(s_thirdTrip);
    }
}

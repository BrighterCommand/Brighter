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
using Paramore.Brighter.MongoDb.Tests.TestDoubles;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_a_mongodb_trip_is_revived_between_the_claim_commands_should_return_the_marked_stamp
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(20);

    private readonly MongoDbTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_trip_is_revived_between_the_claim_commands_should_return_the_marked_stamp()
    {
        // Arrange
        using var held = new HeldFindAfterUpdate();
        var storeA = _provider.CreateStoreOverItsOwnClient(held.OnCommandStarted);
        var storeB = _provider.CreateStoreOverItsOwnClient();
        var duration = TimeSpan.FromMinutes(1);
        var t1 = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var t2 = t1.AddMinutes(2);
        var orders = new RoutingKey("orders");
        await storeB.WriteAsync([new TopicTrip(orders, t1)]);

        // Act
        var ending = Task.Run(() => storeA.EndExpiredAsync(new TripWindow(t1.AddMinutes(1), duration)));
        await Assert.That(held.WaitUntilHeld()).IsTrue().Because("A's find was never held");
        await storeB.WriteAsync([new TopicTrip(orders, t2)]);
        held.Release();
        var ended = await ending.WaitAsync(s_bound);
        var live = await storeB.ReadLiveAsync(new TripWindow(t2, duration));

        // Assert
        var endedTrip = await Assert.That(ended).HasSingleItem();
        await Assert.That(endedTrip.Topic.Value).IsEqualTo("orders");
        await Assert.That(endedTrip.TripTime).IsEqualTo(t1);
        var liveTrip = await Assert.That(live).HasSingleItem();
        await Assert.That(liveTrip.Topic.Value).IsEqualTo("orders");
        await Assert.That(liveTrip.TripTime).IsEqualTo(t2);
    }
}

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

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_mongodb_expired_trips_are_ended_should_return_only_the_rows_its_claim_marked
{
    private readonly MongoDbTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_second_call_ends_a_later_trip_should_return_only_that_trip_in_two_commands()
    {
        // Arrange
        var counter = new TrippedTopicStoreOperationCounter();
        var store = await _provider.CreateCountingStoreAsync(counter);
        var duration = TimeSpan.FromMinutes(1);
        var ordersStamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var invoicesStamp = ordersStamp.AddMinutes(10);
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), ordersStamp), new TopicTrip(new RoutingKey("invoices"), invoicesStamp)]);

        // Act
        counter.Reset();
        var first = await store.EndExpiredAsync(new TripWindow(ordersStamp.AddMinutes(1), duration));
        var firstCommands = counter.Count;

        counter.Reset();
        var second = await store.EndExpiredAsync(new TripWindow(invoicesStamp.AddMinutes(2), duration));
        var secondCommands = counter.Count;

        // Assert
        var ordersTrip = await Assert.That(first).HasSingleItem();
        await Assert.That(ordersTrip.Topic.Value).IsEqualTo("orders");
        await Assert.That(ordersTrip.TripTime).IsEqualTo(ordersStamp);
        await Assert.That(firstCommands).IsEqualTo(2);

        var invoicesTrip = await Assert.That(second).HasSingleItem();
        await Assert.That(invoicesTrip.Topic.Value).IsEqualTo("invoices");
        await Assert.That(invoicesTrip.TripTime).IsEqualTo(invoicesStamp);
        await Assert.That(secondCommands).IsEqualTo(2);
    }
}

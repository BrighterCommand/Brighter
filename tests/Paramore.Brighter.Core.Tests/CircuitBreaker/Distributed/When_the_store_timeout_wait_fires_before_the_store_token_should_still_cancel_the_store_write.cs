#region Licence

/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Core.Tests.CircuitBreaker.Distributed.TestDoubles;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker.Distributed;

public class TripWriteCancellationOrderTests
{
    private static readonly TimeSpan s_storeTimeout = TimeSpan.FromSeconds(2);
    private readonly RoutingKey _orders = new("orders");

    [Test]
    public async Task When_the_store_timeout_wait_fires_before_the_store_token_should_still_cancel_the_store_write()
    {
        // Arrange
        var clock = new ReverseFiringTimeProvider();
        var store = new CancellationWatchingTrippedTopicStore();
        var breaker = new DistributedOutboxCircuitBreaker(store, new OutboxCircuitBreakerOptions { StoreTimeout = s_storeTimeout }, timeProvider: clock);
        var batch = breaker.BeginTripBatch();
        batch.TripTopic(_orders);

        // Act
        var write = batch.WriteAsync();
        await clock.AdvanceAsync(s_storeTimeout);
        await write;

        // Assert
        await Assert.That(await Task.WhenAny(store.WriteCancelled, Task.Delay(TimeSpan.FromSeconds(5)))).IsSameReferenceAs(store.WriteCancelled);
    }
}

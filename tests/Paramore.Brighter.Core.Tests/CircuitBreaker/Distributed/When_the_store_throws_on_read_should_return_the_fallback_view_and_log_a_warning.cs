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
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Core.Tests.CircuitBreaker.Distributed.TestDoubles;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker.Distributed;

public class StoreThrowsOnReadTests
{
    private readonly RoutingKey _orders = new("orders");

    [Test]
    public async Task When_the_store_throws_on_read_should_return_only_the_fallback_view_and_log_a_warning()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var clock = new FakeTimeProvider();
        var options = new OutboxCircuitBreakerOptions { CooldownDuration = TimeSpan.FromSeconds(50), ClockSkewLeeway = TimeSpan.Zero };
        var breaker = new DistributedOutboxCircuitBreaker(new ThrowingOnReadTrippedTopicStore(), options, timeProvider: clock);
        breaker.TripTopic(_orders);
        clock.Advance(TimeSpan.FromSeconds(20));

        // Act
        var topics = await breaker.ReadTrippedTopicsAsync();

        // Assert
        await Assert.That(topics.ToArray()).IsEquivalentTo([_orders], CollectionOrdering.Matching);
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsTrue();
        await Assert.That(breaker.StoreStatus.LastFailure).IsEqualTo("InvalidOperationException");
        await Assert.That(TestCorrelator.GetLogEventsFromCurrentContext()).Contains(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("InvalidOperationException"));
    }
}

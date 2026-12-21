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

public class BreakerStartsDuringStoreOutageTests
{
    private readonly RoutingKey _orders = new("orders");
    private readonly FakeTimeProvider _clock = new();
    private readonly InMemoryTrippedTopicStore _shared = new();
    private readonly OutboxCircuitBreakerOptions _options = new() { CooldownDuration = TimeSpan.FromSeconds(50), ClockSkewLeeway = TimeSpan.Zero };

    [Test]
    public async Task When_a_breaker_starts_while_the_store_cannot_be_read_should_exclude_no_topic_and_log_a_warning()
    {
        // Arrange
        using var context = TestCorrelator.CreateContext();
        var store = new ReadsFailingOnDemandTrippedTopicStore(_shared) { FailReads = true };
        var breaker = new DistributedOutboxCircuitBreaker(store, _options, timeProvider: _clock);

        // Act
        var topics = await breaker.ReadTrippedTopicsAsync();

        // Assert
        await Assert.That(topics).IsEmpty();
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsTrue();
        await Assert.That(TestCorrelator.GetLogEventsFromCurrentContext()).Contains(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("InvalidOperationException"));
    }

    [Test]
    public async Task When_the_store_can_be_read_again_should_use_the_stores_trips()
    {
        // Arrange
        var store = new ReadsFailingOnDemandTrippedTopicStore(_shared) { FailReads = true };
        var breaker = new DistributedOutboxCircuitBreaker(store, _options, timeProvider: _clock);
        var other = new DistributedOutboxCircuitBreaker(_shared, _options, timeProvider: _clock);
        other.TripTopic(_orders);
        await WaitForWriteToReachTheStoreAsync(_orders);
        await breaker.ReadTrippedTopicsAsync();

        // Act
        store.FailReads = false;
        var topics = await breaker.ReadTrippedTopicsAsync();

        // Assert
        await Assert.That(topics.ToArray()).IsEquivalentTo([_orders], CollectionOrdering.Matching);
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsFalse();
    }

    private async Task WaitForWriteToReachTheStoreAsync(RoutingKey topic)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var live = await _shared.ReadLiveAsync(new TripWindow(_clock.GetUtcNow(), _options.CooldownDuration));
            if (live.Any(trip => trip.Topic == topic))
                return;

            await Task.Delay(10);
        }
    }
}

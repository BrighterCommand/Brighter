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
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_a_mongodb_trip_is_revived_between_the_claim_commands_should_announce_one_reset_and_one_trip
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(20);
    private static readonly DateTimeOffset s_start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly RoutingKey s_orders = new("orders");

    private readonly MongoDbTrippedTopicStoreProvider _provider = new();
    private readonly List<Activity> _activities = [];

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_trip_is_revived_between_the_claim_commands_should_announce_one_reset_and_one_trip()
    {
        // Arrange
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource("Paramore.Brighter")
            .ConfigureResource(r => r.AddService("mongodb-revive-tracer"))
            .AddInMemoryExporter(_activities)
            .Build();
        using var held = new HeldFindAfterUpdate();
        var tracer = new BrighterTracer();
        var clock = new FakeTimeProvider(s_start);
        var breakerA = new DistributedOutboxCircuitBreaker(_provider.CreateStoreOverItsOwnClient(held.OnCommandStarted), tracer: tracer, timeProvider: clock);
        var breakerB = new DistributedOutboxCircuitBreaker(_provider.CreateStoreOverItsOwnClient(), tracer: tracer, timeProvider: clock);
        var seeder = _provider.CreateStoreOverItsOwnClient();
        var observer = _provider.CreateStoreOverItsOwnClient();
        var tripLength = new OutboxCircuitBreakerOptions().CooldownDuration + new OutboxCircuitBreakerOptions().ClockSkewLeeway;
        await seeder.WriteAsync([new TopicTrip(s_orders, s_start)]);
        clock.Advance(tripLength + TimeSpan.FromSeconds(1));

        // Act
        var reading = Task.Run(() => breakerA.ReadTrippedTopicsAsync());
        await Assert.That(held.WaitUntilHeld()).IsTrue().Because("A's find was never held");
        clock.Advance(TimeSpan.FromMilliseconds(500));
        var secondStamp = clock.GetUtcNow();
        breakerB.TripTopic(s_orders);
        await WaitUntilLiveAtAsync(observer, secondStamp, tripLength);
        held.Release();
        await reading.WaitAsync(s_bound);
        provider.ForceFlush();

        // Assert
        await Assert.That(SpanCount(CircuitBreakerSpanOperation.Reset)).IsEqualTo(1);
        await Assert.That(SpanCount(CircuitBreakerSpanOperation.Trip)).IsEqualTo(1);
        await Assert.That(SpanCount(CircuitBreakerSpanOperation.ReTrip)).IsEqualTo(0);
    }

    private static async Task WaitUntilLiveAtAsync(IAmATrippedTopicStore observer, DateTimeOffset stamp, TimeSpan tripLength)
    {
        using var timeout = new CancellationTokenSource(s_bound);
        while (true)
        {
            var live = await observer.ReadLiveAsync(new TripWindow(stamp, tripLength), timeout.Token);
            if (live.Any(trip => trip.Topic == s_orders && trip.TripTime == stamp))
                return;

            await Task.Delay(20, timeout.Token);
        }
    }

    private int SpanCount(CircuitBreakerSpanOperation operation)
    {
        lock (_activities)
            return _activities.Count(a => a.DisplayName == $"{s_orders} {operation.ToSpanName()}");
    }
}

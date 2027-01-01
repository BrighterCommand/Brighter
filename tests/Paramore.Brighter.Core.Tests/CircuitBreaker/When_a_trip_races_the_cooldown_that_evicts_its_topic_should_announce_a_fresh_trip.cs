using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Observability;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker;

[NotInParallel]
public class InMemoryTripRacingEvictionTests
{
    [Test]
    public async Task When_a_trip_races_the_cooldown_that_evicts_its_topic_should_announce_a_fresh_trip()
    {
        // Arrange
        var exported = new List<Activity>();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource("Paramore.Brighter")
            .ConfigureResource(r => r.AddService("in-memory-tracer"))
            .AddInMemoryExporter(exported)
            .Build();
        var breaker = new InMemoryOutboxCircuitBreaker(
            new OutboxCircuitBreakerOptions { CooldownCount = 0 },
            new BrighterTracer());
        var topic = new InterruptibleRoutingKey("evicted.while.tripping");

        using var context = TestCorrelator.CreateContext();
        breaker.TripTopic(topic);
        topic.OnNextComparison(breaker.CoolDown);

        // Act
        breaker.TripTopic(topic);

        // Assert
        provider.ForceFlush();
        var spanNames = exported.Select(a => a.DisplayName).Where(name => name.StartsWith(topic.Value, StringComparison.Ordinal));
        await Assert.That(spanNames).IsEquivalentTo(
            [
                SpanName(topic, CircuitBreakerSpanOperation.Trip),
                SpanName(topic, CircuitBreakerSpanOperation.Reset),
                SpanName(topic, CircuitBreakerSpanOperation.Trip)
            ],
            CollectionOrdering.Matching);

        var logEvents = TestCorrelator.GetLogEventsFromCurrentContext().ToList();
        await Assert.That(logEvents.Count(e => e.Level == LogEventLevel.Warning)).IsEqualTo(2);
        await Assert.That(logEvents).DoesNotContain(e => e.Level == LogEventLevel.Debug);

        await Assert.That(breaker.TrippedTopics).Contains(topic);
    }

    private static string SpanName(RoutingKey topic, CircuitBreakerSpanOperation operation) =>
        $"{topic} {operation.ToSpanName()}";

    // The breaker compares keys while looking a topic up, so running an action from that comparison
    // interleaves it with a trip that is in flight, on one thread.
    private sealed class InterruptibleRoutingKey(string name) : RoutingKey(name)
    {
        private Action? _interruption;

        public void OnNextComparison(Action interruption) => _interruption = interruption;

        public override bool Equals(object? obj)
        {
            var interruption = _interruption;
            _interruption = null;
            interruption?.Invoke();

            return base.Equals(obj);
        }

        public override int GetHashCode() => base.GetHashCode();
    }
}

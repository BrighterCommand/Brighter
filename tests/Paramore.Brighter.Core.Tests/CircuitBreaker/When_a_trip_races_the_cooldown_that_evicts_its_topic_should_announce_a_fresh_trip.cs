using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Observability;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using Xunit;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker;

public class InMemoryTripRacingEvictionTests
{
    [Fact]
    public void When_a_trip_races_the_cooldown_that_evicts_its_topic_should_announce_a_fresh_trip()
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
        Assert.Equal(
            [
                SpanName(topic, CircuitBreakerSpanOperation.Trip),
                SpanName(topic, CircuitBreakerSpanOperation.Reset),
                SpanName(topic, CircuitBreakerSpanOperation.Trip)
            ],
            exported.Select(a => a.DisplayName).Where(name => name.StartsWith(topic.Value, StringComparison.Ordinal)));

        var logEvents = TestCorrelator.GetLogEventsFromCurrentContext().ToList();
        Assert.Equal(2, logEvents.Count(e => e.Level == LogEventLevel.Warning));
        Assert.DoesNotContain(logEvents, e => e.Level == LogEventLevel.Debug);

        Assert.Contains(topic, breaker.TrippedTopics);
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

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A circuit breaker that trips nothing and records each call made to it, with the topic for a
/// <see cref="TripTopic"/>.
/// </summary>
public class CountingOutboxCircuitBreaker : IAmAnOutboxCircuitBreaker
{
    private readonly object _lock = new();
    private readonly List<string> _calls = [];

    public IReadOnlyList<string> Calls
    {
        get { lock (_lock) return _calls.ToList(); }
    }

    public void CoolDown()
    {
        lock (_lock)
            _calls.Add("CoolDown");
    }

    public void TripTopic(RoutingKey topic)
    {
        lock (_lock)
            _calls.Add($"TripTopic({topic.Value})");
    }

    public IEnumerable<RoutingKey> TrippedTopics => [];
}

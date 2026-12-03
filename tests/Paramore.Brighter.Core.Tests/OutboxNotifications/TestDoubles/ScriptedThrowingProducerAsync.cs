#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An async producer whose every send throws the exception it was given.
/// </summary>
public class ScriptedThrowingProducerAsync(RoutingKey topic, Exception failure) : IAmAMessageProducerAsync
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public Task SendAsync(Message message, CancellationToken cancellationToken = default) => throw failure;

    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => throw failure;

    public ValueTask DisposeAsync() => default;
}

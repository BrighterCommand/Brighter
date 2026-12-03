#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An async producer whose sends throw the exceptions it was given, one per send and in turn,
/// and succeed once they run out.
/// </summary>
public class SequencedThrowingProducerAsync(RoutingKey topic, params Exception[] failures) : IAmAMessageProducerAsync
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public int SendCount { get; private set; }

    public Task SendAsync(Message message, CancellationToken cancellationToken = default)
    {
        var send = SendCount++;
        if (send < failures.Length)
        {
            throw failures[send];
        }

        return Task.CompletedTask;
    }

    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => SendAsync(message, cancellationToken);

    public ValueTask DisposeAsync() => default;
}

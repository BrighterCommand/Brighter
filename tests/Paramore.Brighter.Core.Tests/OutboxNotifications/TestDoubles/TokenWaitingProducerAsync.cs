#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An async producer whose send waits until its cancellation token is cancelled and then throws the cancellation,
/// and says when the send has started.
/// </summary>
public class TokenWaitingProducerAsync(RoutingKey topic) : IAmAMessageProducerAsync
{
    private readonly TaskCompletionSource _sendStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public Task SendStarted => _sendStarted.Task;

    public async Task SendAsync(Message message, CancellationToken cancellationToken = default)
    {
        _sendStarted.TrySetResult();
        await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
    }

    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => SendAsync(message, cancellationToken);

    public ValueTask DisposeAsync() => default;
}

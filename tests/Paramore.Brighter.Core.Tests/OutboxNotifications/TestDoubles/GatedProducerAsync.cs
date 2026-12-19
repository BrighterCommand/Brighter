#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An async producer whose sends wait until the test releases them and then succeed. It says when the first send
/// has started and counts the sends.
/// </summary>
public class GatedProducerAsync(RoutingKey topic) : IAmAMessageProducerAsync
{
    private readonly TaskCompletionSource _sendStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _sendCount;

    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public Task SendStarted => _sendStarted.Task;

    public int SendCount => Volatile.Read(ref _sendCount);

    public void Release() => _released.TrySetResult();

    public async Task SendAsync(Message message, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _sendCount);
        _sendStarted.TrySetResult();
        await _released.Task.WaitAsync(cancellationToken);
    }

    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => SendAsync(message, cancellationToken);

    public ValueTask DisposeAsync() => default;
}

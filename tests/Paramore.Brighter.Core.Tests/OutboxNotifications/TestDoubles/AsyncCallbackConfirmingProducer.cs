#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A producer with sync and async roles that confirms through its async callback, and raises any
/// confirmation result it is asked to confirm.
/// </summary>
public class AsyncCallbackConfirmingProducer(RoutingKey topic)
    : IAmAMessageProducerSync, IAmAMessageProducerAsync, ISupportPublishConfirmation, ISupportPublishConfirmationAsync
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public bool UseAsyncPublishConfirmation => true;

    public event Action<PublishConfirmationResult>? OnMessagePublished
    {
        add { }
        remove { }
    }

    public event Func<PublishConfirmationResult, Task>? OnMessagePublishedAsync;

    public void Send(Message message)
    {
    }

    public void SendWithDelay(Message message, TimeSpan? delay)
    {
    }

    public Task SendAsync(Message message, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SendWithDelayAsync(Message message, TimeSpan? delay, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task ConfirmAsync(PublishConfirmationResult result) => OnMessagePublishedAsync.InvokeAllAsync(result);

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => default;
}

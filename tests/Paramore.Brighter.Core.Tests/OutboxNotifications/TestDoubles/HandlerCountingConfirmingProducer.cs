#nullable enable

using System;
using System.Diagnostics;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A confirming producer that counts the handlers added to its confirmation event.
/// </summary>
public class HandlerCountingConfirmingProducer(RoutingKey topic) : IAmAMessageProducerSync, ISupportPublishConfirmation
{
    private Action<PublishConfirmationResult>? _confirmed;

    public int HandlerCount => _confirmed?.GetInvocationList().Length ?? 0;

    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public event Action<PublishConfirmationResult> OnMessagePublished
    {
        add => _confirmed += value;
        remove => _confirmed -= value;
    }

    public void Send(Message message)
    {
    }

    public void SendWithDelay(Message message, TimeSpan? delay)
    {
    }

    public void Dispose()
    {
    }
}

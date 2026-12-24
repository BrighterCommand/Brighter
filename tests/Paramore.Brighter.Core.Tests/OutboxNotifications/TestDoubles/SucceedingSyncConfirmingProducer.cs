#nullable enable

using System;
using System.Diagnostics;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A sync producer that supports publish confirmation, accepts every send without confirming it,
/// and raises any confirmation result it is asked to confirm.
/// </summary>
public class SucceedingSyncConfirmingProducer(RoutingKey topic) : IAmAMessageProducerSync, ISupportPublishConfirmation
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public event Action<PublishConfirmationResult>? OnMessagePublished;

    public void Send(Message message)
    {
    }

    public void SendWithDelay(Message message, TimeSpan? delay)
    {
    }

    public void Confirm(PublishConfirmationResult result) => OnMessagePublished?.Invoke(result);

    public void Dispose()
    {
    }
}

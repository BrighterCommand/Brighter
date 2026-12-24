#nullable enable

using System;
using System.Diagnostics;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A sync producer that supports publish confirmation, throws the exception it was given from every send,
/// and raises any confirmation result it is asked to confirm.
/// </summary>
public class SyncConfirmingProducer(RoutingKey topic, Exception failure) : IAmAMessageProducerSync, ISupportPublishConfirmation
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public event Action<PublishConfirmationResult>? OnMessagePublished;

    public void Send(Message message) => throw failure;

    public void SendWithDelay(Message message, TimeSpan? delay) => throw failure;

    public void Confirm(PublishConfirmationResult result) => OnMessagePublished?.Invoke(result);

    public void Dispose()
    {
    }
}

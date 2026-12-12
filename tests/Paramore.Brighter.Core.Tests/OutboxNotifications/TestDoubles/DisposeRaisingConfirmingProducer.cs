#nullable enable

using System;
using System.Diagnostics;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A sync producer that supports publish confirmation and, when it is disposed, raises a failed confirmation
/// for the message it was given, as a producer that flushes its pending confirmations on dispose would.
/// </summary>
public class DisposeRaisingConfirmingProducer(RoutingKey topic, Id messageId) : IAmAMessageProducerSync, ISupportPublishConfirmation
{
    public Publication Publication { get; } = new() { Topic = topic };

    public Activity? Span { get; set; }

    public IAmAMessageScheduler? Scheduler { get; set; }

    public event Action<PublishConfirmationResult>? OnMessagePublished;

    public void Send(Message message) => throw new NotSupportedException("not sent in this test");

    public void SendWithDelay(Message message, TimeSpan? delay) => throw new NotSupportedException("not sent in this test");

    public void Dispose() => OnMessagePublished?.Invoke(new PublishConfirmationResult(false, messageId, topic, null));
}

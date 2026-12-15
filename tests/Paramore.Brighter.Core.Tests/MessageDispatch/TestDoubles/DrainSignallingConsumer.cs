#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

/// <summary>
/// An in-memory consumer that tells a <see cref="DrainSignal"/> when a receive finds nothing.
/// </summary>
internal sealed class DrainSignallingConsumer(DrainSignal signal, InMemoryMessageConsumer inner)
    : IAmAMessageConsumerSync, IAmAMessageConsumerAsync, IHaveAMessagingSystem
{
    public MessagingSystem MessagingSystem => inner.MessagingSystem;

    public Message[] Receive(TimeSpan? timeOut = null)
    {
        var receive = signal.BeginReceive();
        return Signalled(receive, inner.Receive(timeOut));
    }

    public async Task<Message[]> ReceiveAsync(TimeSpan? timeOut = null, CancellationToken cancellationToken = default)
    {
        var receive = signal.BeginReceive();
        return Signalled(receive, await inner.ReceiveAsync(timeOut, cancellationToken));
    }

    public void Acknowledge(Message message) => inner.Acknowledge(message);

    public Task AcknowledgeAsync(Message message, CancellationToken cancellationToken = default)
        => inner.AcknowledgeAsync(message, cancellationToken);

    public void Nack(Message message) => inner.Nack(message);

    public Task NackAsync(Message message, CancellationToken cancellationToken = default)
        => inner.NackAsync(message, cancellationToken);

    public void Purge() => inner.Purge();

    public Task PurgeAsync(CancellationToken cancellationToken = default) => inner.PurgeAsync(cancellationToken);

    public bool Reject(Message message, MessageRejectionReason? reason = null) => inner.Reject(message, reason);

    public Task<bool> RejectAsync(Message message, MessageRejectionReason? reason = null, CancellationToken cancellationToken = default)
        => inner.RejectAsync(message, reason, cancellationToken);

    public bool Requeue(Message message, TimeSpan? delay = null) => inner.Requeue(message, delay);

    public Task<bool> RequeueAsync(Message message, TimeSpan? delay = null, CancellationToken cancellationToken = default)
        => inner.RequeueAsync(message, delay, cancellationToken);

    public void Dispose() => inner.Dispose();

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    private Message[] Signalled(long receive, Message[] messages)
    {
#pragma warning disable CS0618 // Message types still identify an empty receive.
        if (messages.All(message => message.Header.MessageType == MessageType.MT_NONE))
#pragma warning restore CS0618
            signal.EmptyReceive(messages[0].Header.Topic, receive);

        return messages;
    }
}

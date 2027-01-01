#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

internal sealed class InMemoryFailingSettlementConsumer(RoutingKey topic) : IAmAMessageConsumerSync, IAmAMessageConsumerAsync
{
    private readonly Queue<Message> _messages = new();
    private Id? _failingId;

    public Exception? AcknowledgeFailure { get; set; }
    public Exception? RejectFailure { get; set; }
    public Exception? NackFailure { get; set; }
    public List<Id> Acknowledged { get; } = [];
    public List<Id> NegativelyAcknowledged { get; } = [];
    public bool IsDisposed { get; private set; }

    public void Enqueue(Message failing, Message subsequent)
    {
        _failingId = failing.Id;
        _messages.Enqueue(failing);
        _messages.Enqueue(subsequent);
    }

    public Message[] Receive(TimeSpan? timeOut = null)
        => [_messages.Count > 0 ? _messages.Dequeue() : MessageFactory.CreateQuitMessage(topic)];

    public Task<Message[]> ReceiveAsync(TimeSpan? timeOut = null, CancellationToken cancellationToken = default)
        => Task.FromResult(Receive(timeOut));

    public void Acknowledge(Message message)
    {
        ThrowIfFailing(message, AcknowledgeFailure);
        Acknowledged.Add(message.Id);
    }

    public async Task AcknowledgeAsync(Message message, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        Acknowledge(message);
    }

    public bool Reject(Message message, MessageRejectionReason? reason = null)
    {
        ThrowIfFailing(message, RejectFailure);
        return true;
    }

    public async Task<bool> RejectAsync(Message message, MessageRejectionReason? reason = null, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return Reject(message, reason);
    }

    public void Nack(Message message)
    {
        NegativelyAcknowledged.Add(message.Id);
        ThrowIfFailing(message, NackFailure);
    }

    public async Task NackAsync(Message message, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        Nack(message);
    }

    public bool Requeue(Message message, TimeSpan? delay = null) => true;

    public Task<bool> RequeueAsync(Message message, TimeSpan? delay = null, CancellationToken cancellationToken = default)
        => Task.FromResult(Requeue(message, delay));

    public void Purge() => _messages.Clear();

    public Task PurgeAsync(CancellationToken cancellationToken = default)
    {
        Purge();
        return Task.CompletedTask;
    }

    public void Dispose() => IsDisposed = true;

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private void ThrowIfFailing(Message message, Exception? failure)
    {
        if (failure is not null && message.Id == _failingId)
            throw failure;
    }
}

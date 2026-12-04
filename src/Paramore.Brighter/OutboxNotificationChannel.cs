#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;

namespace Paramore.Brighter;

/// <summary>
/// The outbox notifications of one publication, held until a subscriber reads them.
/// </summary>
public sealed class OutboxNotificationChannel : IAmAnOutboxNotificationChannel
{
    private readonly Channel<OutboxNotification> _buffer;
    private readonly OutboxNotificationKind _kinds;
    private long _droppedCount;

    internal OutboxNotificationChannel(ProducerKey key, OutboxNotificationOptions options)
    {
        Key = key;
        Capacity = options.Capacity;
        _kinds = options.Kinds;
        _buffer = System.Threading.Channels.Channel.CreateBounded<OutboxNotification>(
            new BoundedChannelOptions(Capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                AllowSynchronousContinuations = false,
                SingleReader = false,
                SingleWriter = false
            },
            _ => Interlocked.Increment(ref _droppedCount));
    }

    /// <inheritdoc />
    public ProducerKey Key { get; }

    /// <summary>
    /// The most undelivered notifications this channel holds.
    /// </summary>
    public int Capacity { get; }

    /// <inheritdoc />
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    /// <inheritdoc />
    public async IAsyncEnumerable<OutboxNotification> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_buffer.Reader.TryRead(out var notification))
            {
                yield return notification;
                continue;
            }

            if (!await _buffer.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                yield break;
        }
    }

    internal void Raise(Id messageId, RoutingKey? topic, OutboxNotificationKind kind, Exception? exception, DateTimeOffset occurredAt)
    {
        if ((kind & _kinds) == 0)
            return;

        var notification = new OutboxNotification(messageId, topic ?? RoutingKey.Empty, kind, exception, occurredAt);
        if (!_buffer.Writer.TryWrite(notification))
            Interlocked.Increment(ref _droppedCount);
    }

    internal void Close() => _buffer.Writer.TryComplete();
}

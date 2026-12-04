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

using System.Collections.Generic;
using System.Threading;

namespace Paramore.Brighter;

/// <summary>
/// The outbox notifications of one publication.
/// </summary>
public interface IAmAnOutboxNotificationChannel
{
    /// <summary>
    /// The topic and type of the publication this channel belongs to.
    /// </summary>
    ProducerKey Key { get; }

    /// <summary>
    /// The total number of notifications dropped so far, readable at any time.
    /// </summary>
    long DroppedCount { get; }

    /// <summary>
    /// Reads the notifications as they arrive, until the channel is closed and empty.
    /// </summary>
    /// <param name="cancellationToken">Checked before each notification is taken and before the end is reported, and cancels a wait for the next one.</param>
    /// <returns>The notifications, in the order they were raised.</returns>
    IAsyncEnumerable<OutboxNotification> ReadAllAsync(CancellationToken cancellationToken = default);
}

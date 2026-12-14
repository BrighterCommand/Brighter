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
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;

/// <summary>
/// Tells a test when a message pump has finished everything it was given, so the test need not sleep and hope.
/// A pump handles one message at a time, and only asks its consumer for another once it has acknowledged, rejected or
/// requeued the last, and emptied its channel's buffer. So a receive that began after the test asked, and found
/// nothing, means that the pump has drained.
/// </summary>
internal sealed class DrainSignal
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<string, long> _lastEmptyReceive = new();
    private long _receives;

    public DrainSignallingConsumer Observe(InMemoryMessageConsumer consumer) => new(this, consumer);

    public DrainSignallingChannelFactory ChannelFactory(InternalBus bus, TimeProvider timeProvider) => new(this, bus, timeProvider);

    public long BeginReceive() => Interlocked.Increment(ref _receives);

    public void EmptyReceive(RoutingKey topic, long receive) =>
        _lastEmptyReceive.AddOrUpdate(topic.Value, receive, (_, last) => Math.Max(last, receive));

    /// <summary>
    /// Waits until a pump on the topic has drained, or until the pump ends, when there is nothing to wait for.
    /// </summary>
    /// <param name="topic">The topic the pump reads</param>
    /// <param name="pump">The running pump, if the test has it</param>
    /// <exception cref="TimeoutException">The pump is running but has not drained</exception>
    public async Task WhenDrainedAsync(RoutingKey topic, Task? pump = null)
    {
        var asked = Interlocked.Read(ref _receives);
        var waited = Stopwatch.StartNew();
        while (!(_lastEmptyReceive.TryGetValue(topic.Value, out var last) && last > asked))
        {
            if (pump is { IsCompleted: true })
                return;

            if (waited.Elapsed > s_limit)
                throw new TimeoutException($"The pump on {topic.Value} did not drain within {s_limit}");

            await Task.Delay(5);
        }
    }
}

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

using System;
using System.Threading;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

// After a consumer cancels and closes, RabbitMQ can return its unacknowledged messages to the queue slightly after
// it confirms the close, so a single read straight afterwards can find the queue empty.
internal static class ReadyMessageExtensions
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(5);

    public static async Task WaitForReadyMessages(this IModel channel, string queueName, uint expectedCount = 1)
    {
        var ready = SpinWait.SpinUntil(() => channel.MessageCount(queueName) >= expectedCount, s_timeout);
        await Assert.That(ready).IsTrue().Because($"Queue {queueName} did not have {expectedCount} ready message(s) within {s_timeout}");
    }
}

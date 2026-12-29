#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.InMemory.Tests.Outbox;

public class ReplayDuringDispatchedReadTests
{
    private const int Messages = 1000;
    private const int Reads = 1000;

    [Test]
    public async Task When_a_causation_replay_races_a_dispatched_messages_read_should_not_report_the_replayed_messages()
    {
        // Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var outbox = new InMemoryOutbox(timeProvider);
        const string causationId = "causation-1";
        var context = new RequestContext();
        context.Bag[RequestContextBagNames.CausationId] = causationId;
        var ids = Enumerable.Range(0, Messages).Select(i => new Id($"m{i}")).ToArray();
        foreach (var id in ids)
        {
            outbox.Add(
                new Message(new MessageHeader(id, new RoutingKey("orders"), MessageType.MT_EVENT), new MessageBody("{}")),
                context);
        }
        using var stop = new CancellationTokenSource();
        var dispatchAndReplay = OffTheThreadPool(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                foreach (var id in ids)
                    outbox.MarkDispatched(id, context, start);

                outbox.ReplayCausation(causationId, context);
            }
        });

        // Act
        var reported = new List<Message>();
        for (var read = 0; read < Reads; read++)
            reported.AddRange(outbox.DispatchedMessages(TimeSpan.FromMinutes(1), context));
        stop.Cancel();
        await dispatchAndReplay;

        // Assert
        await Assert.That(reported.Select(message => message.Id.Value).Distinct()).IsEmpty();
    }

    private static Task OffTheThreadPool(Action action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

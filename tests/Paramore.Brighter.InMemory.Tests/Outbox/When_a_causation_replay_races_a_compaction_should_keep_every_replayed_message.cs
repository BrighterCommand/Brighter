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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.InMemory.Tests.Outbox;

public class ReplayDuringCompactionTests
{
    private const int OlderDispatched = 1000;
    private const int Replayed = 500;
    private const int Rounds = 500;

    [Test]
    public async Task When_a_causation_replay_races_a_compaction_should_keep_every_replayed_message()
    {
        // Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var outbox = new InMemoryOutbox(timeProvider)
        {
            ExpirationScanInterval = TimeSpan.Zero,
            EntryTimeToLive = TimeSpan.MaxValue,
            EntryLimit = OlderDispatched + Replayed,
            CompactionPercentage = 1.0
        };
        var context = new RequestContext();
        const string causationId = "causation-1";
        var replayContext = new RequestContext();
        replayContext.Bag[RequestContextBagNames.CausationId] = causationId;
        foreach (var id in Ids("older", OlderDispatched))
        {
            outbox.Add(AMessage(id), context);
            outbox.MarkDispatched(id, context, start - TimeSpan.FromMinutes(1));
        }
        var replayedIds = Ids("replayed", Replayed);
        foreach (var id in replayedIds)
            outbox.Add(AMessage(id), replayContext);

        // Act
        await OffTheThreadPool(() =>
        {
            for (var round = 0; round < Rounds; round++)
            {
                foreach (var id in replayedIds)
                    outbox.MarkDispatched(id, replayContext, start);

                outbox.Add(AMessage(new Id($"new-{round}")), context);
                outbox.ReplayCausation(causationId, replayContext);
            }
        });

        // Assert
        await Assert.That(replayedIds.Count(id => outbox.Get(id, replayContext).Id == id)).IsEqualTo(Replayed);
    }

    private static Task OffTheThreadPool(Action action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static Id[] Ids(string prefix, int count) =>
        Enumerable.Range(0, count).Select(i => new Id($"{prefix}-{i}")).ToArray();

    private static Message AMessage(Id id) =>
        new(new MessageHeader(id, new RoutingKey("orders"), MessageType.MT_EVENT), new MessageBody("{}"));
}

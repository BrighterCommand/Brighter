#region Licence
/* The MIT License (MIT)
Copyright © 2026 Tom Longhurst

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
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.InMemory.Tests.Outbox;

public class ReplayAfterCompactionSelectionTests
{
    private const int Messages = 500;
    private const int Rounds = 200;

    [Test]
    public async Task When_a_causation_replay_follows_a_compaction_selection_should_not_lose_the_replayed_messages()
    {
        // Arrange
        const string causationId = "causation-1";
        var replayContext = new RequestContext();
        replayContext.Bag[RequestContextBagNames.CausationId] = causationId;
        var ids = Enumerable.Range(0, Messages).Select(i => new Id($"m{i}")).ToArray();
        var lostAfterReplay = 0;

        for (var round = 0; round < Rounds; round++)
        {
            var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
            var outbox = new InMemoryOutbox(timeProvider)
            {
                EntryLimit = Messages,
                CompactionPercentage = 0,
                EntryTimeToLive = TimeSpan.MaxValue
            };
            foreach (var id in ids)
            {
                outbox.Add(AMessage(id), replayContext);
                outbox.MarkDispatched(id, replayContext, timeProvider.GetUtcNow());
            }
            timeProvider.Advance(outbox.ExpirationScanInterval);
            outbox.Add(AMessage(new Id("over-the-limit")), new RequestContext());

            // Act
            Thread.SpinWait(round % 100 * 30);
            outbox.ReplayCausation(causationId, replayContext);
            var keptByReplay = outbox.EntryCount;
            Thread.SpinWait(20_000);
            lostAfterReplay += keptByReplay - outbox.EntryCount;
        }

        // Assert
        await Assert.That(lostAfterReplay).IsEqualTo(0);
    }

    private static Message AMessage(Id id) =>
        new(new MessageHeader(id, new RoutingKey("orders"), MessageType.MT_EVENT), new MessageBody("{}"));
}

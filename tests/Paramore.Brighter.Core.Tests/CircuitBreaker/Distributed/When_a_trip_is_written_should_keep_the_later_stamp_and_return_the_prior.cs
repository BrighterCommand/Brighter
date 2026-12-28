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

using System;
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Core.Tests.CircuitBreaker.Distributed;

public class InMemoryTrippedTopicStoreKeepsLaterStampTests
{
    private InMemoryTrippedTopicStore Store { get; } = new();

    private static readonly DateTimeOffset s_firstStamp = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior()
    {
        // Arrange
        var topic = new RoutingKey($"orders-{Uuid.NewAsString()}");
        var firstStamp = s_firstStamp;
        var laterStamp = firstStamp.AddSeconds(10);
        var earlierStamp = firstStamp.AddSeconds(-10);

        // Act
        var first = await Assert.That(await Store.WriteAsync([new TopicTrip(topic, firstStamp)])).HasSingleItem();
        var later = await Assert.That(await Store.WriteAsync([new TopicTrip(topic, laterStamp)])).HasSingleItem();
        var earlier = await Assert.That(await Store.WriteAsync([new TopicTrip(topic, earlierStamp)])).HasSingleItem();
        var live = await Store.ReadLiveAsync(new TripWindow(laterStamp.AddSeconds(1), TimeSpan.FromHours(1)));

        // Assert
        await Assert.That(first.PriorTripTime).IsNull();
        await Assert.That(first.StoredTripTime).IsEqualTo(firstStamp);
        await Assert.That(first.LeftEnded).IsFalse();

        await Assert.That(later.PriorTripTime).IsEqualTo(firstStamp);
        await Assert.That(later.StoredTripTime).IsEqualTo(laterStamp);

        await Assert.That(earlier.PriorTripTime).IsEqualTo(laterStamp);
        await Assert.That(earlier.StoredTripTime).IsEqualTo(laterStamp);

        var liveTrip = await Assert.That(live.Where(trip => trip.Topic == topic)).HasSingleItem();
        await Assert.That(liveTrip.TripTime).IsEqualTo(laterStamp);
    }
}

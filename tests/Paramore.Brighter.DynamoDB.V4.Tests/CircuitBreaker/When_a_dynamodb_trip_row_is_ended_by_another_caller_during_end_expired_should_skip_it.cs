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
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.DynamoDB.V4.Tests.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

[Property("Category", "DynamoDB")]
public class DynamoDbTripRowEndedByAnotherCallerTests
{
    private readonly DynamoDbTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_dynamodb_trip_row_is_ended_by_another_caller_during_end_expired_should_skip_it()
    {
        // Arrange
        var stamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var window = new TripWindow(stamp.AddMinutes(10), TimeSpan.FromMinutes(1));
        var otherCallersEnd = stamp.AddMinutes(5);
        var writer = await _provider.CreateStoreAsync();
        await writer.WriteAsync(
        [
            new TopicTrip(new RoutingKey("orders"), stamp),
            new TopicTrip(new RoutingKey("payments"), stamp),
            new TopicTrip(new RoutingKey("refunds"), stamp)
        ]);
        var losingStore = _provider.CreateStoreOver(new EndsTheRowFirstDynamoDbClient("orders", otherCallersEnd.UtcTicks));

        // Act
        var ended = await losingStore.EndExpiredAsync(window);

        // Assert
        await Assert.That(ended.Select(trip => trip.Topic.Value).Order()).IsEquivalentTo(["payments", "refunds"], CollectionOrdering.Matching);
        await Assert.That(await _provider.ReadEndedAtAsync("orders")).IsEqualTo(otherCallersEnd.UtcTicks);
    }
}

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
using System.Threading.Tasks;
using Paramore.Brighter.CircuitBreaker;
using Xunit;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

[Trait("Category", "DynamoDB")]
public class DynamoDbEndedTripRevivedExpiryTests : IAsyncLifetime
{
    private readonly DynamoDbTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_an_ended_dynamodb_trip_is_revived_should_move_its_expiry_forward()
    {
        // Arrange
        await _provider.CreateStoreAsync();
        var store = _provider.CreateStoreOver(Const.DynamoDbClient, TimeSpan.FromDays(7));
        var t1 = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var t3 = t1.AddHours(2);
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), t1)]);
        var ended = await store.EndExpiredAsync(new TripWindow(t1.AddHours(1), TimeSpan.FromMinutes(1)));
        Assert.Single(ended);

        // Act
        var results = await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), t3)]);

        // Assert
        Assert.False(results[0].LeftEnded);
        Assert.Equal(t3.AddDays(7).ToUnixTimeSeconds(), await _provider.ReadExpiresAtAsync("orders"));
    }
}

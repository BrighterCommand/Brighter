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
using MongoDB.Bson;
using MongoDB.Driver;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDb;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_a_mongodb_trip_is_re_tripped_later_should_move_its_expiry_forward : IDisposable
{
    private readonly string _databaseName = $"brighter_trip_retrip_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;

    public When_a_mongodb_trip_is_re_tripped_later_should_move_its_expiry_forward()
    {
        _database = Const.Client.GetDatabase(_databaseName);
    }

    [Test]
    public async Task When_a_later_trip_is_written_with_a_ttl_should_move_time_stamp_to_the_later_stamp()
    {
        // Arrange
        var store = CreateStore(TimeSpan.FromDays(7));
        var first = new DateTimeOffset(2026, 3, 4, 5, 6, 7, 891, TimeSpan.Zero);
        var later = first.AddMinutes(5);
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), first)]);

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), later)]);

        // Assert
        await AssertTimeStampAsync("orders", later);
    }

    [Test]
    public async Task When_a_later_trip_is_written_with_no_ttl_should_move_time_stamp_to_the_later_stamp()
    {
        // Arrange
        var store = CreateStore(null);
        var first = new DateTimeOffset(2026, 3, 4, 5, 6, 7, 891, TimeSpan.Zero);
        var later = first.AddMinutes(5);
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), first)]);

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), later)]);

        // Assert
        await AssertTimeStampAsync("orders", later);
    }

    private MongoDbTrippedTopicStore CreateStore(TimeSpan? ttl) =>
        new(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists,
                TimeToLive = ttl
            }
        });

    private async Task AssertTimeStampAsync(string topic, DateTimeOffset stamp)
    {
        var raw = await _database.GetCollection<BsonDocument>(_collectionName)
            .Find(new BsonDocument("_id", topic)).SingleAsync();

        var timeStamp = raw["TimeStamp"];
        await Assert.That(timeStamp.BsonType).IsEqualTo(BsonType.DateTime);
        await Assert.That(timeStamp.AsBsonDateTime.MillisecondsSinceEpoch).IsEqualTo(stamp.ToUnixTimeMilliseconds());
    }

    public void Dispose() => Const.Client.DropDatabase(_databaseName);
}

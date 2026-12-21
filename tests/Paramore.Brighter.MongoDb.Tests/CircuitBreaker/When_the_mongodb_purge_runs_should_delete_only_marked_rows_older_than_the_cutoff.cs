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
using MongoDB.Bson;
using MongoDB.Driver;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDb;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_the_mongodb_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff : IDisposable
{
    private readonly string _databaseName = $"brighter_trip_purge_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;

    public When_the_mongodb_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff()
    {
        _database = Const.Client.GetDatabase(_databaseName);
    }

    [Test]
    public async Task When_the_purge_runs_should_keep_unmarked_revived_and_recently_marked_rows()
    {
        // Arrange
        var store = new MongoDbTrippedTopicStore(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists
            }
        });
        var now = DateTimeOffset.UtcNow;
        var twoDaysBack = now.AddDays(-2);
        var tripLength = TimeSpan.FromMinutes(10);
        var oldStamp = twoDaysBack - tripLength - TimeSpan.FromHours(1);

        await store.WriteAsync(
        [
            new TopicTrip(new RoutingKey("old-ended"), oldStamp),
            new TopicTrip(new RoutingKey("revived"), oldStamp)
        ]);
        var endedTwoDaysBack = await store.EndExpiredAsync(new TripWindow(twoDaysBack, tripLength));
        await Assert.That(endedTwoDaysBack.Count).IsEqualTo(2);

        await store.WriteAsync([new TopicTrip(new RoutingKey("revived"), now)]);
        await store.WriteAsync(
        [
            new TopicTrip(new RoutingKey("unmarked"), now),
            new TopicTrip(new RoutingKey("recently-ended"), now.AddHours(-1))
        ]);
        var endedNow = await store.EndExpiredAsync(new TripWindow(now, tripLength));
        await Assert.That(endedNow).HasSingleItem();

        // Act
        var cutoff = now.AddDays(-1);
        await _database.GetCollection<BsonDocument>(_collectionName).DeleteManyAsync(
            Builders<BsonDocument>.Filter.Lt("EndedAt", cutoff.UtcTicks));

        // Assert
        var remaining = (await _database.GetCollection<BsonDocument>(_collectionName)
                .Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
            .Select(document => document["_id"].AsString)
            .Order()
            .ToArray();
        await Assert.That(remaining).DoesNotContain("old-ended");
        await Assert.That(remaining).Contains("revived");
        await Assert.That(remaining).Contains("unmarked");
        await Assert.That(remaining).Contains("recently-ended");
        await Assert.That(remaining.Length).IsEqualTo(3);
    }

    public void Dispose() => Const.Client.DropDatabase(_databaseName);
}

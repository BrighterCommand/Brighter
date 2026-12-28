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
public class When_the_mongodb_trip_collection_is_created_if_not_exists_should_key_each_topic_by_id : IDisposable
{
    private readonly string _databaseName = $"brighter_trip_id_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;

    public When_the_mongodb_trip_collection_is_created_if_not_exists_should_key_each_topic_by_id()
    {
        _database = Const.Client.GetDatabase(_databaseName);
    }

    [Test]
    public async Task When_the_trip_collection_is_created_if_not_exists_should_key_each_topic_by_id()
    {
        // Arrange
        await _database.CreateCollectionAsync($"other_{Guid.NewGuid():N}");
        var store = new MongoDbTrippedTopicStore(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists,
                TimeToLive = null
            }
        });
        await Assert.That(await CollectionNamesAsync()).DoesNotContain(_collectionName);

        // Act
        for (var i = 1; i <= 3; i++)
        {
            await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), DateTimeOffset.UtcNow.AddSeconds(i))]);
        }

        // Assert
        await Assert.That(await CollectionNamesAsync()).Contains(_collectionName);

        var collection = _database.GetCollection<BsonDocument>(_collectionName);
        var documents = await collection.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        var document = await Assert.That(documents).HasSingleItem();
        await Assert.That(document["_id"].BsonType).IsEqualTo(BsonType.String);
        await Assert.That(document["_id"].AsString).IsEqualTo("orders");

        using var cursor = await collection.Indexes.ListAsync();
        var indexes = await cursor.ToListAsync();
        var only = await Assert.That(indexes).HasSingleItem();
        await Assert.That(only["name"].AsString).IsEqualTo("_id_");
        await Assert.That(only.Contains("expireAfterSeconds")).IsFalse();
    }

    private async Task<System.Collections.Generic.List<string>> CollectionNamesAsync()
    {
        using var names = await _database.ListCollectionNamesAsync();
        return await names.ToListAsync();
    }

    public void Dispose() => Const.Client.DropDatabase(_databaseName);
}

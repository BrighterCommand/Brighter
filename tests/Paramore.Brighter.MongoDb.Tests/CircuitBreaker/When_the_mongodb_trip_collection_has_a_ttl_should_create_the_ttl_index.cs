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
using Xunit;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Trait("Category", "MongoDB")]
public class When_the_mongodb_trip_collection_has_a_ttl_should_create_the_ttl_index : IDisposable
{
    private static readonly TimeSpan s_ttl = TimeSpan.FromDays(7);
    private readonly string _databaseName = $"brighter_trip_ttl_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;

    public When_the_mongodb_trip_collection_has_a_ttl_should_create_the_ttl_index()
    {
        _database = Const.Client.GetDatabase(_databaseName);
    }

    [Fact]
    public async Task When_the_trip_collection_has_a_ttl_under_validate_should_create_the_ttl_index()
    {
        // Arrange
        await _database.CreateCollectionAsync(_collectionName);
        var store = CreateStore(OnResolvingACollection.Validate, s_ttl);

        // Act
        await store.ReadLiveAsync(new TripWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));

        // Assert
        await AssertTtlIndexAsync();
    }

    [Fact]
    public async Task When_the_trip_collection_has_a_ttl_under_create_if_not_exists_should_create_the_ttl_index()
    {
        // Arrange
        var store = CreateStore(OnResolvingACollection.CreateIfNotExists, s_ttl);

        // Act
        await store.ReadLiveAsync(new TripWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));

        // Assert
        await AssertTtlIndexAsync();
    }

    [Fact]
    public async Task When_the_trip_collection_has_a_ttl_under_assume_should_create_the_collection_and_the_ttl_index()
    {
        // Arrange
        var store = CreateStore(OnResolvingACollection.Assume, s_ttl);

        // Act
        await store.ReadLiveAsync(new TripWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));

        // Assert
        using var names = await _database.ListCollectionNamesAsync();
        Assert.Contains(_collectionName, await names.ToListAsync());
        await AssertTtlIndexAsync();
    }

    [Fact]
    public async Task When_the_trip_collection_has_no_ttl_should_create_no_ttl_index()
    {
        // Arrange
        var store = CreateStore(OnResolvingACollection.CreateIfNotExists, null);

        // Act
        await store.ReadLiveAsync(new TripWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));

        // Assert
        var indexes = await ListIndexesAsync();
        var only = Assert.Single(indexes);
        Assert.Equal("_id_", only["name"].AsString);
    }

    private MongoDbTrippedTopicStore CreateStore(OnResolvingACollection mode, TimeSpan? ttl) =>
        new(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = mode,
                TimeToLive = ttl
            }
        });

    private async Task<System.Collections.Generic.List<BsonDocument>> ListIndexesAsync()
    {
        using var cursor = await _database.GetCollection<BsonDocument>(_collectionName).Indexes.ListAsync();
        return await cursor.ToListAsync();
    }

    private async Task AssertTtlIndexAsync()
    {
        var indexes = await ListIndexesAsync();
        var ttlIndex = Assert.Single(indexes, index => index["name"].AsString == $"brighter_ttl_{_collectionName}");
        Assert.Equal(1, ttlIndex["key"].AsBsonDocument.ElementCount);
        Assert.StartsWith("TimeStamp", ttlIndex["key"].AsBsonDocument.Names.Single());
        Assert.Equal((long)s_ttl.TotalSeconds, ttlIndex["expireAfterSeconds"].ToInt64());
    }

    public void Dispose() => Const.Client.DropDatabase(_databaseName);
}

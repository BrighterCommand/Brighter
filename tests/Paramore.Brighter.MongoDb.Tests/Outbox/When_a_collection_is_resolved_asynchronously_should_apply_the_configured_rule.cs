#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;

namespace Paramore.Brighter.MongoDb.Tests.Outbox;

[Property("Category", "MongoDB")]
public class When_a_collection_is_resolved_asynchronously_should_apply_the_configured_rule : IDisposable
{
    private readonly string _databaseName = $"brighter_async_resolution_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"Outbox{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;

    public When_a_collection_is_resolved_asynchronously_should_apply_the_configured_rule()
    {
        _database = Const.Client.GetDatabase(_databaseName);
    }

    [Test]
    public async Task When_a_collection_is_missing_under_validate_should_fault_naming_it()
    {
        //Arrange
        var store = CreateStore(OnResolvingACollection.Validate, null);

        //Act
        Task<IMongoCollection<MongoDbAsyncResolutionDocument>>? resolution = null;
        var thrown = TestExceptionRecorder.Capture(() => { resolution = store.ResolveAsync(); });

        //Assert
        await Assert.That(thrown).IsNull();
        var exception = await Assert.That(() => resolution!).ThrowsExactly<InvalidOperationException>();
        await Assert.That(exception.Message).Contains(_collectionName);
        await Assert.That(await CollectionExistsAsync()).IsFalse();
    }

    [Test]
    public async Task When_a_collection_is_missing_under_create_if_not_exists_should_create_it()
    {
        //Arrange
        var store = CreateStore(OnResolvingACollection.CreateIfNotExists, null);

        //Act
        await store.ResolveAsync();

        //Assert
        await Assert.That(await CollectionExistsAsync()).IsTrue();
    }

    [Test]
    public async Task When_a_ttl_is_configured_under_assume_should_create_the_ttl_index()
    {
        //Arrange
        await _database.CreateCollectionAsync(_collectionName);
        var store = CreateStore(OnResolvingACollection.Assume, TimeSpan.FromHours(1));

        //Act
        await store.ResolveAsync();

        //Assert
        using var cursor = await _database.GetCollection<BsonDocument>(_collectionName).Indexes.ListAsync();
        var ttlIndex = await Assert.That((await cursor.ToListAsync()).Where(index => index.Contains("expireAfterSeconds"))).HasSingleItem();
        await Assert.That(ttlIndex["name"].AsString).IsEqualTo($"brighter_ttl_{_collectionName}");
        await Assert.That(ttlIndex["expireAfterSeconds"].ToInt64()).IsEqualTo(3600L);
    }

    [Test]
    public async Task When_a_collection_is_resolved_twice_should_reuse_the_first_resolution()
    {
        //Arrange
        var store = CreateStore(OnResolvingACollection.CreateIfNotExists, TimeSpan.FromHours(1));

        //Act
        var first = await store.ResolveAsync();
        var second = await store.ResolveAsync();

        //Assert
        await Assert.That(second).IsSameReferenceAs(first);
    }

    private MongoDbAsyncResolutionStore CreateStore(OnResolvingACollection mode, TimeSpan? ttl)
        => new(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            Outbox = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = mode,
                TimeToLive = ttl
            }
        });

    private async Task<bool> CollectionExistsAsync()
    {
        using var cursor = await _database.ListCollectionNamesAsync();
        return (await cursor.ToListAsync()).Contains(_collectionName);
    }

    public void Dispose() => Const.Client.DropDatabase(_databaseName);
}

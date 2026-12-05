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
using System.Threading;
using System.Threading.Tasks;
using FakeItEasy;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.TestDoubles;

/// <summary>
/// A connection provider whose trip collection throws a duplicate-key <see cref="MongoCommandException"/> from its first
/// <c>FindOneAndUpdateAsync</c> calls, then forwards to a real collection.
/// </summary>
public sealed class DuplicateKeyOnFindOneAndUpdateConnectionProvider : IAmAMongoDbConnectionProvider
{
    private const int DuplicateKeyCode = 11000;

    private int _calls;

    /// <summary>
    /// Creates the provider over a real client.
    /// </summary>
    /// <param name="realClient">The client the collection forwards to once it stops failing.</param>
    /// <param name="databaseName">The database the trip collection lives in.</param>
    /// <param name="failures">How many <c>FindOneAndUpdateAsync</c> calls throw before the rest are forwarded.</param>
    public DuplicateKeyOnFindOneAndUpdateConnectionProvider(IMongoClient realClient, string databaseName, int failures)
    {
        var client = A.Fake<IMongoClient>(options => options.Wrapping(realClient));
        var database = A.Fake<IMongoDatabase>(options => options.Wrapping(realClient.GetDatabase(databaseName)));

        A.CallTo(() => client.GetDatabase(A<string>._, A<MongoDatabaseSettings>._)).Returns(database);
        A.CallTo(() => database.GetCollection<TrippedTopicDocument>(A<string>._, A<MongoCollectionSettings>._))
            .ReturnsLazily(call => Wrap(realClient, databaseName, call.GetArgument<string>(0)!, failures));
        Client = client;
    }

    /// <summary>Gets the client whose collection throws duplicate-key errors.</summary>
    public IMongoClient Client { get; }

    /// <summary>Gets how many <c>FindOneAndUpdateAsync</c> calls the collection has received.</summary>
    public int FindOneAndUpdateCalls => Volatile.Read(ref _calls);

    private IMongoCollection<TrippedTopicDocument> Wrap(IMongoClient realClient, string databaseName, string name, int failures)
    {
        var real = realClient.GetDatabase(databaseName).GetCollection<TrippedTopicDocument>(name);
        var collection = A.Fake<IMongoCollection<TrippedTopicDocument>>(options => options.Wrapping(real));
        A.CallTo(() => collection.FindOneAndUpdateAsync(
                A<FilterDefinition<TrippedTopicDocument>>._,
                A<UpdateDefinition<TrippedTopicDocument>>._,
                A<FindOneAndUpdateOptions<TrippedTopicDocument, TrippedTopicDocument>>._,
                A<CancellationToken>._))
            .ReturnsLazily(call =>
            {
                if (Interlocked.Increment(ref _calls) <= failures)
                    throw DuplicateKey();

                return real.FindOneAndUpdateAsync(
                    call.GetArgument<FilterDefinition<TrippedTopicDocument>>(0)!,
                    call.GetArgument<UpdateDefinition<TrippedTopicDocument>>(1)!,
                    call.GetArgument<FindOneAndUpdateOptions<TrippedTopicDocument, TrippedTopicDocument>>(2),
                    call.GetArgument<CancellationToken>(3));
            });
        return collection;
    }

    private static MongoCommandException DuplicateKey()
    {
        var connection = new ConnectionId(new ServerId(new ClusterId(1), new System.Net.DnsEndPoint("localhost", 27017)));
        var result = new BsonDocument { { "ok", 0 }, { "code", DuplicateKeyCode }, { "errmsg", "E11000 duplicate key error" } };
        return new MongoCommandException(connection, "E11000 duplicate key error", new BsonDocument("findAndModify", "trips"), result);
    }
}

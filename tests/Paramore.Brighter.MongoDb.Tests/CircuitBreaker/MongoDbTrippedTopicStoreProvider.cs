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
using MongoDB.Driver.Core.Events;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDB.Tests.CircuitBreaker.TrippedTopics;
using Paramore.Brighter.MongoDb;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

public sealed class MongoDbTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private static readonly string[] s_countedCommands = ["find", "findAndModify", "update", "getMore", "aggregate", "delete", "insert"];

    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";

    public Task<IAmATrippedTopicStore> CreateStoreAsync() =>
        Task.FromResult<IAmATrippedTopicStore>(CreateStoreOverTheSameTable());

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new MongoDbTrippedTopicStore(ConfigurationFor(Const.Client));

    public IAmATrippedTopicStore CreateStoreOverItsOwnClient(Action<CommandStartedEvent>? onCommandStarted = null)
    {
        var settings = MongoClientSettings.FromConnectionString(Const.ConnectionString);
        if (onCommandStarted is not null)
            settings.ClusterConfigurator = builder => builder.Subscribe(onCommandStarted);

        return new MongoDbTrippedTopicStore(ConfigurationFor(new MongoClient(settings)));
    }

    public Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter) =>
        Task.FromResult<IAmATrippedTopicStore>(new MongoDbTrippedTopicStore(ConfigurationFor(CreateCountingClient(counter))));

    public async Task<int> CountRowsAsync() =>
        (int)await Collection().CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

    /// <summary>
    /// Holds the backend with a TCP proxy, below the driver, that drops the server's replies once armed, so the driver
    /// waits on the token it was given until it is cancelled.
    /// </summary>
    /// <param name="holdFor">Unused: the proxy drops replies until the setup is released.</param>
    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var counter = new TrippedTopicStoreOperationCounter();
        var server = new MongoUrl(Const.ConnectionString).Server;
        var proxy = new HeldReplyProxy(server.Host, server.Port);
        proxy.Start();
        var store = new MongoDbTrippedTopicStore(ConfigurationFor(CreateCountingClient(counter, proxy.Port)));
        await store.ReadLiveAsync(new TripWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));
        proxy.HoldReplies();

        return new TrippedTopicStoreCancellationSetup(
            store,
            storeHeld: true,
            release: () =>
            {
                proxy.Dispose();
                return ValueTask.CompletedTask;
            },
            counter);
    }

    public async Task DeleteStoreAsync()
    {
        try
        {
            await Const.Client.GetDatabase(Const.DatabaseName).DropCollectionAsync(_collectionName);
        }
        catch (Exception)
        {
        }
    }

    private IMongoCollection<BsonDocument> Collection() =>
        Const.Client.GetDatabase(Const.DatabaseName).GetCollection<BsonDocument>(_collectionName);

    private MongoDbConfiguration ConfigurationFor(IMongoClient client) =>
        new(client, Const.DatabaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists
            }
        };

    private static IMongoClient CreateCountingClient(TrippedTopicStoreOperationCounter counter, int? proxyPort = null)
    {
        var settings = MongoClientSettings.FromConnectionString(Const.ConnectionString);
        if (proxyPort is not null)
        {
            settings.Server = new MongoServerAddress("127.0.0.1", proxyPort.Value);
            settings.DirectConnection = true;
        }
        settings.ClusterConfigurator = builder => builder.Subscribe<CommandStartedEvent>(started =>
        {
            if (Array.IndexOf(s_countedCommands, started.CommandName) >= 0)
            {
                counter.Increment();
            }
        });

        return new MongoClient(settings);
    }
}

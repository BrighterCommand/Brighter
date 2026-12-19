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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MongoDB.Driver;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;
using Paramore.Brighter.Outbox.MongoDb;
using Xunit;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Trait("Category", "MongoDB")]
public class When_two_first_mongodb_writes_of_a_topic_race_should_both_succeed : IAsyncLifetime
{
    private const int Repetitions = 1000;
    private const int PairsInFlight = 50;

    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() =>
        Const.Client.GetDatabase(Const.DatabaseName).DropCollectionAsync(_collectionName);

    [Fact]
    public async Task When_two_first_writes_of_a_topic_race_should_both_succeed()
    {
        // Arrange
        var storeA = new MongoDbTrippedTopicStore(ConfigurationFor(Const.Client));
        var storeB = new MongoDbTrippedTopicStore(ConfigurationFor(Const.Client));
        var earlier = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var later = earlier.AddSeconds(5);
        await storeA.WriteAsync([new TopicTrip(new RoutingKey("warm-up"), earlier)]);

        // Act
        var racedPairs = new List<(TripWriteResult A, TripWriteResult B)>();
        foreach (var batch in Enumerable.Range(0, Repetitions).Chunk(PairsInFlight))
        {
            var pairs = await Task.WhenAll(batch.Select(async repetition =>
            {
                var topic = new RoutingKey($"topic-{repetition}");
                var writeA = Task.Run(() => storeA.WriteAsync([new TopicTrip(topic, earlier)]));
                var writeB = Task.Run(() => storeB.WriteAsync([new TopicTrip(topic, later)]));
                return (A: (await writeA).Single(), B: (await writeB).Single());
            }));
            racedPairs.AddRange(pairs);
        }

        var live = await storeA.ReadLiveAsync(new TripWindow(later, TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(Repetitions, racedPairs.Count);
        Assert.All(racedPairs, pair => Assert.Equal(1, new[] { pair.A, pair.B }.Count(result => result.PriorTripTime is null)));
        Assert.All(racedPairs, pair => Assert.Equal(later, pair.B.StoredTripTime));
        Assert.Equal(Repetitions, live.Count(trip => trip.Topic.Value.StartsWith("topic-")));
        Assert.All(live.Where(trip => trip.Topic.Value.StartsWith("topic-")), trip => Assert.Equal(later, trip.TripTime));
    }

    [Fact]
    public async Task When_a_first_write_meets_a_duplicate_key_should_retry_once_and_succeed()
    {
        // Arrange
        var provider = new DuplicateKeyOnFindOneAndUpdateConnectionProvider(Const.Client, Const.DatabaseName, failures: 1);
        var store = new MongoDbTrippedTopicStore(provider, ConfigurationFor(Const.Client));
        var stamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        // Act
        var results = await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), stamp)]);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(stamp, result.StoredTripTime);
        Assert.Equal(2, provider.FindOneAndUpdateCalls);
    }

    [Fact]
    public async Task When_a_retried_write_meets_a_second_duplicate_key_should_throw_it()
    {
        // Arrange
        var provider = new DuplicateKeyOnFindOneAndUpdateConnectionProvider(Const.Client, Const.DatabaseName, failures: 2);
        var store = new MongoDbTrippedTopicStore(provider, ConfigurationFor(Const.Client));
        var stamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        // Act
        var exception = await Record.ExceptionAsync(() => store.WriteAsync([new TopicTrip(new RoutingKey("orders"), stamp)]));

        // Assert
        var commandException = Assert.IsType<MongoCommandException>(exception);
        Assert.Equal(11000, commandException.Code);
        Assert.Equal(2, provider.FindOneAndUpdateCalls);
    }

    private MongoDbConfiguration ConfigurationFor(IMongoClient client) =>
        new(client, Const.DatabaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists
            }
        };
}

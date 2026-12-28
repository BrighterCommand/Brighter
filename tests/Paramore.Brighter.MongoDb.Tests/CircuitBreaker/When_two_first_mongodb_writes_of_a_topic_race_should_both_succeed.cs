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

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class When_two_first_mongodb_writes_of_a_topic_race_should_both_succeed
{
    private const int Repetitions = 1000;
    private const int PairsInFlight = 50;

    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() =>
        Const.Client.GetDatabase(Const.DatabaseName).DropCollectionAsync(_collectionName);

    [Test]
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
        await Assert.That(racedPairs.Count).IsEqualTo(Repetitions);
        foreach (var pair in racedPairs)
        {
            await Assert.That(new[] { pair.A, pair.B }.Count(result => result.PriorTripTime is null)).IsEqualTo(1);
        }
        foreach (var pair in racedPairs)
        {
            await Assert.That(pair.B.StoredTripTime).IsEqualTo(later);
        }
        await Assert.That(live.Count(trip => trip.Topic.Value.StartsWith("topic-"))).IsEqualTo(Repetitions);
        foreach (var trip in live.Where(trip => trip.Topic.Value.StartsWith("topic-")))
        {
            await Assert.That(trip.TripTime).IsEqualTo(later);
        }
    }

    [Test]
    public async Task When_a_first_write_meets_a_duplicate_key_should_retry_once_and_succeed()
    {
        // Arrange
        var provider = new DuplicateKeyOnFindOneAndUpdateConnectionProvider(Const.Client, Const.DatabaseName, failures: 1);
        var store = new MongoDbTrippedTopicStore(provider, ConfigurationFor(Const.Client));
        var stamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        // Act
        var results = await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), stamp)]);

        // Assert
        var result = await Assert.That(results).HasSingleItem();
        await Assert.That(result.StoredTripTime).IsEqualTo(stamp);
        await Assert.That(provider.FindOneAndUpdateCalls).IsEqualTo(2);
    }

    [Test]
    public async Task When_a_retried_write_meets_a_second_duplicate_key_should_throw_it()
    {
        // Arrange
        var provider = new DuplicateKeyOnFindOneAndUpdateConnectionProvider(Const.Client, Const.DatabaseName, failures: 2);
        var store = new MongoDbTrippedTopicStore(provider, ConfigurationFor(Const.Client));
        var stamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        // Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => store.WriteAsync([new TopicTrip(new RoutingKey("orders"), stamp)]));

        // Assert
        var commandException = await Assert.That(exception).IsTypeOf<MongoCommandException>();
        await Assert.That(commandException.Code).IsEqualTo(11000);
        await Assert.That(provider.FindOneAndUpdateCalls).IsEqualTo(2);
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

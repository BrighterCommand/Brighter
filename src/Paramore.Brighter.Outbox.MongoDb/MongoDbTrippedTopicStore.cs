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

using MongoDB.Bson;
using MongoDB.Driver;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.MongoDb;

namespace Paramore.Brighter.Outbox.MongoDb;

/// <summary>
/// Shares tripped topics between instances through a collection beside the outbox's in MongoDb.
/// </summary>
/// <remarks>
/// The store keeps one document per topic, keeps the later of the stored and written stamps, and marks a document ended
/// rather than deleting it. Stamps are stored as UTC ticks in 64-bit integers, because a BSON date holds only milliseconds.
/// Each topic is written by one atomic pipeline upsert, retried once on a duplicate-key error, as a relational store retries a
/// deadlock; the server retries a racing first upsert itself from MongoDb 4.2, so the retry covers only the older race. Ending expired trips marks them with a claim token in one command
/// and reads back the documents that carry the token in a second.
/// </remarks>
public class MongoDbTrippedTopicStore : BaseMongoDb<TrippedTopicDocument>, IAmATrippedTopicStore
{
    private const long UnixEpochTicks = 621355968000000000;
    private const int TicksPerMillisecond = 10000;
    private const int DuplicateKeyCode = 11000;
    private static readonly TimeSpan s_minimumTimeToLive = TimeSpan.FromDays(7);

    /// <summary>
    /// Creates a store over the trip collection a configuration names.
    /// </summary>
    /// <param name="connectionProvider">The MongoDB connection provider, supplying the client.</param>
    /// <param name="configuration">The configuration whose <see cref="IAmAMongoDbConfiguration.TrippedTopics"/> names the trip collection.</param>
    /// <exception cref="ArgumentException">The configuration names no trip collection.</exception>
    /// <exception cref="ConfigurationException">The trip collection's name is not a safe identifier, or its time to live is under 7 days.</exception>
    public MongoDbTrippedTopicStore(IAmAMongoDbConnectionProvider connectionProvider, IAmAMongoDbConfiguration configuration)
        : base(connectionProvider, configuration, TripCollectionOf(configuration))
    {
    }

    /// <summary>
    /// Creates a store over the trip collection a configuration names, with a new <see cref="MongoDbConnectionProvider"/>.
    /// </summary>
    /// <param name="configuration">The configuration whose <see cref="IAmAMongoDbConfiguration.TrippedTopics"/> names the trip collection.</param>
    /// <exception cref="ArgumentException">The configuration names no trip collection.</exception>
    /// <exception cref="ConfigurationException">The trip collection's name is not a safe identifier, or its time to live is under 7 days.</exception>
    public MongoDbTrippedTopicStore(IAmAMongoDbConfiguration configuration)
        : this(new MongoDbConnectionProvider(configuration), configuration)
    {
    }

    private static MongoDbCollectionConfiguration TripCollectionOf(IAmAMongoDbConfiguration configuration)
    {
        var tripped = configuration.TrippedTopics ?? throw new ArgumentException("TrippedTopics can't be null");
        Identifiers.AssertSafe(tripped.Name, nameof(IAmAMongoDbConfiguration.TrippedTopics));
        if (tripped.TimeToLive < s_minimumTimeToLive)
            throw new ConfigurationException($"The trip collection's time to live must be at least {s_minimumTimeToLive.TotalDays} days, but is {tripped.TimeToLive}");
        return tripped;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> EndExpiredAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        var claimToken = Guid.NewGuid().ToString("N");

        var unmarkedAndExpired = Builders<TrippedTopicDocument>.Filter.And(
            Builders<TrippedTopicDocument>.Filter.Eq(trip => trip.EndedAt, null),
            Builders<TrippedTopicDocument>.Filter.Lte(trip => trip.TripTime, window.Cutoff.UtcTicks));
        var mark = Pipeline(new BsonDocument("$set", new BsonDocument
        {
            { nameof(TrippedTopicDocument.EndedAt), window.Now.UtcTicks },
            { nameof(TrippedTopicDocument.ClaimToken), claimToken },
            { nameof(TrippedTopicDocument.ClaimedTripTime), "$" + nameof(TrippedTopicDocument.TripTime) }
        }));

        await collection.UpdateManyAsync(unmarkedAndExpired, mark, cancellationToken: cancellationToken).ConfigureAwait(false);

        var claimed = Builders<TrippedTopicDocument>.Filter.Eq(trip => trip.ClaimToken, claimToken);
        var options = new FindOptions<TrippedTopicDocument> { Projection = Builders<TrippedTopicDocument>.Projection
            .Include(trip => trip.Topic).Include(trip => trip.ClaimedTripTime) };
        using var cursor = await collection.FindAsync(claimed, options, cancellationToken).ConfigureAwait(false);
        var documents = await cursor.ToListAsync(cancellationToken).ConfigureAwait(false);

        return documents.Select(document => new TopicTrip(new RoutingKey(document.Topic), ToStamp(document.ClaimedTripTime!.Value))).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> ReadLiveAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);

        var live = Builders<TrippedTopicDocument>.Filter.And(
            Builders<TrippedTopicDocument>.Filter.Eq(trip => trip.EndedAt, null),
            Builders<TrippedTopicDocument>.Filter.Gt(trip => trip.TripTime, window.Cutoff.UtcTicks));
        var options = new FindOptions<TrippedTopicDocument> { Projection = Builders<TrippedTopicDocument>.Projection
            .Include(trip => trip.Topic).Include(trip => trip.TripTime) };
        using var cursor = await collection.FindAsync(live, options, cancellationToken).ConfigureAwait(false);
        var documents = await cursor.ToListAsync(cancellationToken).ConfigureAwait(false);

        return documents.Select(document => new TopicTrip(new RoutingKey(document.Topic), ToStamp(document.TripTime))).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TripWriteResult>> WriteAsync(IReadOnlyList<TopicTrip> trips, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var inOrdinalTopicOrder = InOrdinalTopicOrder(trips);
        var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<TripWriteResult>(inOrdinalTopicOrder.Count);
        foreach (var trip in inOrdinalTopicOrder)
        {
            var stored = await UpsertOnceMoreOnDuplicateKeyAsync(collection, trip, cancellationToken).ConfigureAwait(false);

            results.Add(new TripWriteResult(
                trip.Topic,
                stored.PriorTripTime is { } prior ? ToStamp(prior) : null,
                ToStamp(stored.TripTime),
                stored.EndedAt is not null));
        }

        return results;
    }

    private static async Task<TrippedTopicDocument> UpsertOnceMoreOnDuplicateKeyAsync(
        IMongoCollection<TrippedTopicDocument> collection, TopicTrip trip, CancellationToken cancellationToken)
    {
        try
        {
            return await UpsertAsync(collection, trip, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDuplicateKey(exception))
        {
            return await UpsertAsync(collection, trip, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Task<TrippedTopicDocument> UpsertAsync(
        IMongoCollection<TrippedTopicDocument> collection, TopicTrip trip, CancellationToken cancellationToken) =>
        collection.FindOneAndUpdateAsync(
            Builders<TrippedTopicDocument>.Filter.Eq(document => document.Topic, trip.Topic.Value),
            UpsertPipeline(trip.TripTime.UtcTicks),
            new FindOneAndUpdateOptions<TrippedTopicDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
            cancellationToken);

    private static bool IsDuplicateKey(Exception exception) => exception switch
    {
        MongoCommandException command => command.Code == DuplicateKeyCode,
        MongoWriteException write => write.WriteError?.Category == ServerErrorCategory.DuplicateKey,
        _ => false
    };

    private static List<TopicTrip> InOrdinalTopicOrder(IReadOnlyList<TopicTrip> trips)
    {
        var distinctTopics = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trip in trips)
        {
            if (!distinctTopics.Add(trip.Topic.Value))
                throw new ArgumentException($"The topic {trip.Topic.Value} appears more than once in the write", nameof(trips));
        }

        return trips.OrderBy(trip => trip.Topic.Value, StringComparer.Ordinal).ToList();
    }

    private static UpdateDefinition<TrippedTopicDocument> UpsertPipeline(long writtenTicks)
    {
        var storedTripTime = "$" + nameof(TrippedTopicDocument.TripTime);
        var storedEndedAt = new BsonDocument("$ifNull", new BsonArray { "$" + nameof(TrippedTopicDocument.EndedAt), BsonNull.Value });
        var isUnmarked = new BsonDocument("$eq", new BsonArray { storedEndedAt, BsonNull.Value });
        var isInserted = new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", storedTripTime), "missing" });
        var written = new BsonDocument("$literal", writtenTicks);

        var priorTripTime = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$and", new BsonArray { new BsonDocument("$not", new BsonArray { isInserted }), isUnmarked }),
            storedTripTime,
            BsonNull.Value
        });
        var endedAt = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$not", new BsonArray { isUnmarked }),
                new BsonDocument("$lte", new BsonArray { written, storedTripTime })
            }),
            "$" + nameof(TrippedTopicDocument.EndedAt),
            BsonNull.Value
        });
        var tripTime = new BsonDocument("$max", new BsonArray { storedTripTime, written });
        var timeStamp = new BsonDocument("$toDate", new BsonDocument("$divide", new BsonArray
        {
            new BsonDocument("$subtract", new BsonArray { tripTime, UnixEpochTicks }),
            TicksPerMillisecond
        }));

        return Pipeline(new BsonDocument("$set", new BsonDocument
        {
            { nameof(TrippedTopicDocument.PriorTripTime), priorTripTime },
            { nameof(TrippedTopicDocument.EndedAt), endedAt },
            { nameof(TrippedTopicDocument.TripTime), tripTime },
            { nameof(TrippedTopicDocument.TimeStamp), timeStamp }
        }));
    }

    private static UpdateDefinition<TrippedTopicDocument> Pipeline(BsonDocument stage) =>
        Builders<TrippedTopicDocument>.Update.Pipeline(
            new BsonDocumentStagePipelineDefinition<TrippedTopicDocument, TrippedTopicDocument>([stage]));

    private static DateTimeOffset ToStamp(long utcTicks) => new(utcTicks, TimeSpan.Zero);
}

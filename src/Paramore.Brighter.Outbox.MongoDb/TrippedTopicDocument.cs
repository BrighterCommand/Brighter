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
using MongoDB.Bson.Serialization.Attributes;
using Paramore.Brighter.MongoDb;

namespace Paramore.Brighter.Outbox.MongoDb;

/// <summary>
/// A trip row in the MongoDb trip collection, one document per topic.
/// </summary>
public class TrippedTopicDocument : IMongoDbCollectionTTL
{
    /// <summary>
    /// The topic, held as the document's <c>_id</c>.
    /// </summary>
    [BsonId]
    public string Topic { get; set; } = string.Empty;

    /// <summary>
    /// The stamp of the trip, as UTC ticks.
    /// </summary>
    public long TripTime { get; set; }

    /// <summary>
    /// The stamp held before the last write, as UTC ticks, when that row was not marked ended.
    /// </summary>
    public long? PriorTripTime { get; set; }

    /// <summary>
    /// When the trip was marked ended, as UTC ticks. Null while the trip is not marked.
    /// </summary>
    public long? EndedAt { get; set; }

    /// <summary>
    /// The token of the last ending call that marked this row.
    /// </summary>
    public string? ClaimToken { get; set; }

    /// <summary>
    /// The stamp that call marked ended, as UTC ticks.
    /// </summary>
    public long? ClaimedTripTime { get; set; }

    /// <summary>
    /// The kept stamp, as a BSON date, which the collection's TTL index reads.
    /// </summary>
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset TimeStamp { get; set; }

    /// <summary>
    /// Always null: the TTL index's <c>expireAfter</c> applies to every row.
    /// </summary>
    [BsonIgnoreIfNull]
    public long? ExpireAfterSeconds { get; set; }
}

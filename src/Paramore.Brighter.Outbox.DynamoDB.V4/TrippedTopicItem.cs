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

using Amazon.DynamoDBv2.DataModel;

namespace Paramore.Brighter.Outbox.DynamoDB.V4;

/// <summary>
/// The shape of a row in the table that shares tripped topics between instances.
/// </summary>
/// <remarks>
/// <see cref="DynamoDbTrippedTopicStore"/> reads and writes the table through the low-level client, so this class exists to
/// define the table: build it with <c>DynamoDbTableFactory.GenerateCreateTableRequest</c>. Stamps are UTC ticks.
/// </remarks>
[DynamoDBTable("brighter_tripped_topics")]
public class TrippedTopicItem
{
    /// <summary>
    /// The topic the trip is for; the table's hash key.
    /// </summary>
    [DynamoDBHashKey]
    [DynamoDBProperty]
    public string? Topic { get; set; }

    /// <summary>
    /// The stamp of the latest trip, as UTC ticks.
    /// </summary>
    [DynamoDBProperty]
    public long TripTime { get; set; }

    /// <summary>
    /// When the trip was marked ended, as UTC ticks; absent while the trip is live or has not been ended.
    /// </summary>
    [DynamoDBProperty]
    public long? EndedAt { get; set; }

    /// <summary>
    /// When the row expires and DynamoDB may delete it, as UTC ticks.
    /// </summary>
    [DynamoDBProperty]
    public long? ExpiresAt { get; set; }
}

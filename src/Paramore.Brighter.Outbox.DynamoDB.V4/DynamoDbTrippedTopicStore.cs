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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Paramore.Brighter.BoxProvisioning;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Outbox.DynamoDB.V4;

/// <summary>
/// Shares tripped topics between instances through a table beside the outbox's in DynamoDB.
/// </summary>
/// <remarks>
/// The store keeps one item per topic, keeps the later of the stored and written stamps, and marks an item ended rather than
/// deleting it. Stamps are stored as UTC ticks. Each topic is written by one conditional <c>UpdateItem</c>, which returns the
/// prior item, including when its condition fails: DynamoDB Local and DynamoDB return the stored item in
/// <see cref="ConditionalCheckFailedException.Item"/> when <c>ReturnValuesOnConditionCheckFailure</c> is <c>ALL_OLD</c>.
/// Reading and ending expired trips use a consistent <c>Scan</c>, because the table is small and an index on a sparse
/// attribute would not give a consistent read.
/// </remarks>
public class DynamoDbTrippedTopicStore : IAmATrippedTopicStore
{
    private const string TopicAttribute = nameof(TrippedTopicItem.Topic);
    private const string TripTimeAttribute = nameof(TrippedTopicItem.TripTime);
    private const string EndedAtAttribute = nameof(TrippedTopicItem.EndedAt);
    private const string ExpiresAtAttribute = nameof(TrippedTopicItem.ExpiresAt);
    private const int MinimumTableNameLength = 3;
    private const int MaximumTableNameLength = 255;
    private static readonly TimeSpan s_minimumTimeToLive = TimeSpan.FromDays(7);

    private readonly IAmazonDynamoDB _client;
    private readonly string _tableName;
    private readonly TimeSpan? _timeToLive;

    /// <summary>
    /// Creates a store over a trip table.
    /// </summary>
    /// <param name="client">The DynamoDB client.</param>
    /// <param name="tableName">The table that holds the trips; build it from <see cref="TrippedTopicItem"/>.</param>
    /// <param name="timeToLive">How long a trip row lives before DynamoDB may delete it, at least 7 days; null for no expiry.</param>
    /// <exception cref="ConfigurationException">The table name is not a safe identifier or is not 3 to 255 characters long, or the time to live is under 7 days.</exception>
    public DynamoDbTrippedTopicStore(IAmazonDynamoDB client, string tableName = "brighter_tripped_topics", TimeSpan? timeToLive = null)
    {
        Identifiers.AssertSafe(tableName, nameof(tableName));
        AssertLengthInRange(tableName);
        AssertTimeToLiveAtLeastTheMinimum(timeToLive);
        _client = client;
        _tableName = tableName;
        _timeToLive = timeToLive;
    }

    private static void AssertLengthInRange(string tableName)
    {
        if (tableName.Length is < MinimumTableNameLength or > MaximumTableNameLength)
            throw new ConfigurationException(
                $"The trip table's name must be {MinimumTableNameLength} to {MaximumTableNameLength} characters, but is {tableName.Length}");
    }

    private static void AssertTimeToLiveAtLeastTheMinimum(TimeSpan? timeToLive)
    {
        if (timeToLive < s_minimumTimeToLive)
            throw new ConfigurationException(
                $"The trip table's time to live must be at least {s_minimumTimeToLive.TotalDays} days, but is {timeToLive}");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> EndExpiredAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var items = await ScanAllAsync(
            $"attribute_not_exists({EndedAtAttribute}) AND {TripTimeAttribute} <= :cutoff", window, cancellationToken).ConfigureAwait(false);

        var ended = new List<TopicTrip>(items.Count);
        foreach (var item in items)
        {
            var marked = await MarkEndedAsync(item[TopicAttribute].S, window, cancellationToken).ConfigureAwait(false);
            if (marked is null) continue;

            ended.Add(new TopicTrip(new RoutingKey(marked[TopicAttribute].S), ToStamp(marked[TripTimeAttribute])));
        }

        return ended;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> ReadLiveAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var items = await ScanAllAsync(
            $"attribute_not_exists({EndedAtAttribute}) AND {TripTimeAttribute} > :cutoff", window, cancellationToken).ConfigureAwait(false);

        return items
            .Select(item => new TopicTrip(new RoutingKey(item[TopicAttribute].S), ToStamp(item[TripTimeAttribute])))
            .ToList();
    }

    private async Task<List<Dictionary<string, AttributeValue>>> ScanAllAsync(string filter, TripWindow window, CancellationToken cancellationToken)
    {
        var items = new List<Dictionary<string, AttributeValue>>();
        Dictionary<string, AttributeValue>? startKey = null;
        do
        {
            var scan = await CallAsync(() => _client.ScanAsync(new ScanRequest
            {
                TableName = _tableName,
                ConsistentRead = true,
                FilterExpression = filter,
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":cutoff"] = Ticks(window.Cutoff) },
                ExclusiveStartKey = startKey
            }, cancellationToken)).ConfigureAwait(false);

            items.AddRange(scan.Items ?? []);
            startKey = scan.LastEvaluatedKey is { Count: > 0 } ? scan.LastEvaluatedKey : null;
        } while (startKey is not null);

        return items;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TripWriteResult>> WriteAsync(IReadOnlyList<TopicTrip> trips, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<TripWriteResult>(trips.Count);
        foreach (var trip in trips.OrderBy(trip => trip.Topic.Value, StringComparer.Ordinal))
            results.Add(await WriteOneAsync(trip, cancellationToken).ConfigureAwait(false));

        return results;
    }

    private async Task<TripWriteResult> WriteOneAsync(TopicTrip trip, CancellationToken cancellationToken)
    {
        var request = new UpdateItemRequest
        {
            TableName = _tableName,
            Key = new Dictionary<string, AttributeValue> { [TopicAttribute] = new() { S = trip.Topic.Value } },
            UpdateExpression = $"SET {TripTimeAttribute} = :t{ExpiresAtAssignment()} REMOVE {RemovedAttributes()}",
            ConditionExpression = $"attribute_not_exists({TopicAttribute}) OR {TripTimeAttribute} < :t",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":t"] = Ticks(trip.TripTime) },
            ReturnValues = ReturnValue.ALL_OLD,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD
        };
        if (_timeToLive is { } timeToLive)
            request.ExpressionAttributeValues[":expires"] = UnixSecondsRoundedUp(trip.TripTime + timeToLive);

        try
        {
            var response = await CallAsync(() => _client.UpdateItemAsync(request, cancellationToken)).ConfigureAwait(false);
            return WrittenOver(trip, response.Attributes ?? []);
        }
        catch (ConditionalCheckFailedException lost)
        {
            return LostTo(trip, lost.Item ?? []);
        }
    }

    private static TripWriteResult WrittenOver(TopicTrip trip, Dictionary<string, AttributeValue> prior) =>
        new(trip.Topic, UnmarkedStamp(prior), trip.TripTime, LeftEnded: false);

    private static TripWriteResult LostTo(TopicTrip trip, Dictionary<string, AttributeValue> stored) =>
        new(trip.Topic, UnmarkedStamp(stored), ToStamp(stored[TripTimeAttribute]), stored.ContainsKey(EndedAtAttribute));

    private static DateTimeOffset? UnmarkedStamp(Dictionary<string, AttributeValue> stored) =>
        stored.Count == 0 || stored.ContainsKey(EndedAtAttribute) ? null : ToStamp(stored[TripTimeAttribute]);

    private async Task<Dictionary<string, AttributeValue>?> MarkEndedAsync(string topic, TripWindow window, CancellationToken cancellationToken)
    {
        try
        {
            var response = await CallAsync(() => _client.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = _tableName,
                Key = new Dictionary<string, AttributeValue> { [TopicAttribute] = new() { S = topic } },
                UpdateExpression = $"SET {EndedAtAttribute} = :now",
                ConditionExpression = $"attribute_not_exists({EndedAtAttribute}) AND {TripTimeAttribute} <= :cutoff",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                {
                    [":now"] = Ticks(window.Now),
                    [":cutoff"] = Ticks(window.Cutoff)
                },
                ReturnValues = ReturnValue.ALL_NEW
            }, cancellationToken)).ConfigureAwait(false);

            return response.Attributes;
        }
        catch (ConditionalCheckFailedException)
        {
            return null;
        }
    }

    private async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (ResourceNotFoundException missing)
        {
            throw new ConfigurationException($"The trip table '{_tableName}' does not exist; create it from {nameof(TrippedTopicItem)}", missing);
        }
    }

    private string RemovedAttributes() => _timeToLive is null ? $"{EndedAtAttribute}, {ExpiresAtAttribute}" : EndedAtAttribute;

    private string ExpiresAtAssignment() => _timeToLive is null ? "" : $", {ExpiresAtAttribute} = :expires";

    private static AttributeValue UnixSecondsRoundedUp(DateTimeOffset stamp)
    {
        var ticksSinceEpoch = stamp.UtcTicks - DateTimeOffset.FromUnixTimeSeconds(0).UtcTicks;
        var seconds = (ticksSinceEpoch + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond;
        return new AttributeValue { N = seconds.ToString(CultureInfo.InvariantCulture) };
    }

    private static AttributeValue Ticks(DateTimeOffset stamp) => new() { N = stamp.UtcTicks.ToString(CultureInfo.InvariantCulture) };

    private static DateTimeOffset ToStamp(AttributeValue ticks) =>
        new(long.Parse(ticks.N, CultureInfo.InvariantCulture), TimeSpan.Zero);
}

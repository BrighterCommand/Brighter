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
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.DynamoDB.V4.Tests.TestDoubles;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

[Property("Category", "DynamoDB")]
public class DynamoDbPurgeWithNoTtlTests
{
    private readonly DynamoDbTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_the_dynamodb_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;
        var twoDaysBack = now.AddDays(-2);
        var tripLength = TimeSpan.FromMinutes(10);
        var oldStamp = twoDaysBack - tripLength - TimeSpan.FromHours(1);
        var store = await _provider.CreateStoreAsync();

        await store.WriteAsync(
        [
            new TopicTrip(new RoutingKey("old-1"), oldStamp),
            new TopicTrip(new RoutingKey("old-2"), oldStamp),
            new TopicTrip(new RoutingKey("old-3"), oldStamp)
        ]);
        await Assert.That((await store.EndExpiredAsync(new TripWindow(twoDaysBack, tripLength))).Count).IsEqualTo(3);

        await store.WriteAsync(
        [
            new TopicTrip(new RoutingKey("unmarked"), now),
            new TopicTrip(new RoutingKey("recently-ended"), now.AddHours(-1))
        ]);
        await Assert.That(await store.EndExpiredAsync(new TripWindow(now, tripLength))).HasSingleItem();

        var reviver = await _provider.CreateStoreAsync();
        var revivingClient = new RevivesTheRowBeforeItsDeleteDynamoDbClient(
            topic => reviver.WriteAsync([new TopicTrip(new RoutingKey(topic), now)]));
        var cutoff = now.AddDays(-1);

        // Act
        await PurgeEndedTripsAsync(revivingClient, _provider.TableName, cutoff);

        // Assert
        var remaining = await ReadTopicsAsync();
        await Assert.That(revivingClient.RevivedTopic).IsNotNull();
        await Assert.That(remaining).Contains(revivingClient.RevivedTopic);
        await Assert.That(await _provider.ReadEndedAtAsync(revivingClient.RevivedTopic!)).IsNull();
        await Assert.That(remaining).Contains("unmarked");
        await Assert.That(remaining).Contains("recently-ended");
        await Assert.That(new[] { "old-1", "old-2", "old-3" }.Count(topic => remaining.Contains(topic))).IsEqualTo(1);
        await Assert.That(remaining.Count).IsEqualTo(3);
    }

    // The purge an operator runs when the trip table has no TTL: delete every row marked ended before the cutoff.
    // The delete is conditioned on EndedAt, so a row revived since the scan (EndedAt removed) is kept.
    private static async Task PurgeEndedTripsAsync(IAmazonDynamoDB client, string tableName, DateTimeOffset cutoff)
    {
        var cutoffValue = new AttributeValue { N = cutoff.UtcTicks.ToString() };
        Dictionary<string, AttributeValue>? startKey = null;
        do
        {
            var page = await client.ScanAsync(new ScanRequest
            {
                TableName = tableName,
                ConsistentRead = true,
                FilterExpression = "attribute_exists(EndedAt) AND EndedAt < :cutoff",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":cutoff"] = cutoffValue },
                ExclusiveStartKey = startKey
            });

            foreach (var item in page.Items)
            {
                try
                {
                    await client.DeleteItemAsync(new DeleteItemRequest
                    {
                        TableName = tableName,
                        Key = new Dictionary<string, AttributeValue> { ["Topic"] = item["Topic"] },
                        ConditionExpression = "EndedAt < :cutoff",
                        ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":cutoff"] = cutoffValue }
                    });
                }
                catch (ConditionalCheckFailedException)
                {
                }
            }

            startKey = page.LastEvaluatedKey is { Count: > 0 } ? page.LastEvaluatedKey : null;
        } while (startKey is not null);
    }

    private async Task<HashSet<string>> ReadTopicsAsync()
    {
        var response = await Const.DynamoDbClient.ScanAsync(
            new ScanRequest { TableName = _provider.TableName, ConsistentRead = true });
        return response.Items.Select(item => item["Topic"].S).ToHashSet();
    }
}

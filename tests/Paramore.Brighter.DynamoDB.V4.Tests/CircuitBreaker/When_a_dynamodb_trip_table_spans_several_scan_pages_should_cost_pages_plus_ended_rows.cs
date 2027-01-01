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
using Amazon.DynamoDBv2.Model;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

[Property("Category", "DynamoDB")]
public class DynamoDbTripTableSpansScanPagesTests
{
    private const int RowsPerKind = 12;
    private const int PaddingLength = 300_000;
    private static readonly DateTimeOffset s_now = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private readonly DynamoDbTrippedTopicStoreProvider _provider = new();
    private readonly TrippedTopicStoreOperationCounter _counter = new();
    private readonly TripWindow _window = new(s_now, TimeSpan.FromMinutes(1));

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_dynamodb_read_live_runs_over_a_trip_table_larger_than_one_scan_page_should_return_every_live_row_and_cost_pages()
    {
        // Arrange
        var store = await _provider.CreateCountingStoreAsync(_counter);
        await SeedAsync();
        var pages = await CountScanPagesAsync("attribute_not_exists(EndedAt) AND TripTime > :cutoff");
        await Assert.That(pages > 1).IsTrue();
        _counter.Reset();

        // Act
        var live = await store.ReadLiveAsync(_window);

        // Assert
        await Assert.That(live.Count).IsEqualTo(RowsPerKind);
        await Assert.That(_counter.Count).IsEqualTo(pages);
    }

    [Test]
    public async Task When_dynamodb_end_expired_runs_over_a_trip_table_larger_than_one_scan_page_should_return_every_run_out_row_and_cost_pages_plus_updates()
    {
        // Arrange
        var store = await _provider.CreateCountingStoreAsync(_counter);
        await SeedAsync();
        var pages = await CountScanPagesAsync("attribute_not_exists(EndedAt) AND TripTime <= :cutoff");
        await Assert.That(pages > 1).IsTrue();
        _counter.Reset();

        // Act
        var ended = await store.EndExpiredAsync(_window);

        // Assert
        await Assert.That(ended.Count).IsEqualTo(RowsPerKind);
        await Assert.That(_counter.Count).IsEqualTo(pages + RowsPerKind);
    }

    private async Task SeedAsync()
    {
        var padding = new string('x', PaddingLength);
        var requests = Enumerable.Range(0, RowsPerKind)
            .Select(i => Row($"ended-{i:D3}", _window.Cutoff.AddMinutes(-1), padding))
            .Concat(Enumerable.Range(0, RowsPerKind).Select(i => Row($"live-{i:D3}", _window.Cutoff.AddMinutes(1), padding)))
            .ToList();

        for (var offset = 0; offset < requests.Count; offset += 25)
        {
            await Const.DynamoDbClient.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new Dictionary<string, List<WriteRequest>>
                {
                    [_provider.TableName] = requests.Skip(offset).Take(25).ToList()
                }
            });
        }
    }

    private static WriteRequest Row(string topic, DateTimeOffset tripTime, string padding) =>
        new(new PutRequest(new Dictionary<string, AttributeValue>
        {
            ["Topic"] = new() { S = topic },
            ["TripTime"] = new() { N = tripTime.UtcTicks.ToString() },
            ["Padding"] = new() { S = padding }
        }));

    private async Task<int> CountScanPagesAsync(string filter)
    {
        var pages = 0;
        Dictionary<string, AttributeValue>? startKey = null;
        do
        {
            var response = await Const.DynamoDbClient.ScanAsync(new ScanRequest
            {
                TableName = _provider.TableName,
                ConsistentRead = true,
                FilterExpression = filter,
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                {
                    [":cutoff"] = new() { N = _window.Cutoff.UtcTicks.ToString() }
                },
                ExclusiveStartKey = startKey
            });
            pages++;
            startKey = response.LastEvaluatedKey is { Count: > 0 } ? response.LastEvaluatedKey : null;
        } while (startKey is not null);

        return pages;
    }
}

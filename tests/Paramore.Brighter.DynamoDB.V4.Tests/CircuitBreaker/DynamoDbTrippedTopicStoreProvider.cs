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
using System.Threading.Tasks;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.DataModel;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.DynamoDb.V4;
using Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker.TrippedTopics;
using Paramore.Brighter.DynamoDB.V4.Tests.TestDoubles;
using Paramore.Brighter.Outbox.DynamoDB.V4;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

public sealed class DynamoDbTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private string? _tableName;

    public string TableName => _tableName!;

    public async Task<IAmATrippedTopicStore> CreateStoreAsync()
    {
        await EnsureTableAsync();
        return new DynamoDbTrippedTopicStore(Const.DynamoDbClient, _tableName!);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new DynamoDbTrippedTopicStore(Const.DynamoDbClient, _tableName!);

    public IAmATrippedTopicStore CreateStoreOver(IAmazonDynamoDB client, TimeSpan? timeToLive = null) =>
        new DynamoDbTrippedTopicStore(client, _tableName!, timeToLive);

    public Task<long?> ReadEndedAtAsync(string topic) => ReadNumberAsync(topic, "EndedAt");

    public Task<long?> ReadExpiresAtAsync(string topic) => ReadNumberAsync(topic, "ExpiresAt");

    private async Task<long?> ReadNumberAsync(string topic, string attribute)
    {
        var response = await Const.DynamoDbClient.GetItemAsync(new GetItemRequest
        {
            TableName = _tableName,
            Key = new Dictionary<string, AttributeValue> { ["Topic"] = new() { S = topic } },
            ConsistentRead = true
        });
        return response.Item.TryGetValue(attribute, out var value) ? long.Parse(value.N) : null;
    }

    public async Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter)
    {
        await EnsureTableAsync();
        return new DynamoDbTrippedTopicStore(CreateCountingClient(counter), _tableName!);
    }

    public async Task<int> CountRowsAsync()
    {
        var response = await Const.DynamoDbClient.ScanAsync(
            new ScanRequest { TableName = _tableName, Select = Select.COUNT, ConsistentRead = true });
        return response.Count ?? 0;
    }

    /// <summary>
    /// Holds the backend with an injected delay at the SDK's HTTP transport, below the store, that ends on the token
    /// the SDK passes down.
    /// </summary>
    /// <param name="holdFor">How long each request is delayed before it is forwarded.</param>
    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var counter = new TrippedTopicStoreOperationCounter();
        await EnsureTableAsync();
        var hold = new HoldingHttpMessageHandler(holdFor);
        var store = new DynamoDbTrippedTopicStore(CreateCountingClient(counter, new HoldingHttpClientFactory(hold)), _tableName!);

        return new TrippedTopicStoreCancellationSetup(
            store,
            storeHeld: true,
            release: () =>
            {
                hold.Release();
                return ValueTask.CompletedTask;
            },
            counter);
    }

    public async Task DeleteStoreAsync()
    {
        if (_tableName is null) return;

        try
        {
            var builder = new DynamoDbTableBuilder(Const.DynamoDbClient);
            await builder.Delete([_tableName]);
            await builder.EnsureTablesDeleted([_tableName]);
        }
        catch (Exception)
        {
        }
    }

    private async Task EnsureTableAsync()
    {
        if (_tableName is not null) return;

        var request = new DynamoDbTableFactory().GenerateCreateTableRequest<TrippedTopicItem>(
            new DynamoDbCreateProvisionedThroughput(
                new ProvisionedThroughput { ReadCapacityUnits = 10, WriteCapacityUnits = 10 },
                new Dictionary<string, ProvisionedThroughput?>()));
        request.TableName = $"{request.TableName}_{Guid.NewGuid():N}";

        var builder = new DynamoDbTableBuilder(Const.DynamoDbClient);
        await builder.Build(request);
        await builder.EnsureTablesReady([request.TableName], TableStatus.ACTIVE);
        _tableName = request.TableName;
    }

    private static AmazonDynamoDBClient CreateCountingClient(
        TrippedTopicStoreOperationCounter counter, HttpClientFactory? httpClientFactory = null)
    {
        var config = new AmazonDynamoDBConfig { ServiceURL = "http://localhost:8000" };
        if (httpClientFactory is not null)
            config.HttpClientFactory = httpClientFactory;
        var client = new AmazonDynamoDBClient(new BasicAWSCredentials("FakeAccessKey", "FakeSecretKey"), config);
        client.BeforeRequestEvent += (_, _) => counter.Increment();
        return client;
    }
}

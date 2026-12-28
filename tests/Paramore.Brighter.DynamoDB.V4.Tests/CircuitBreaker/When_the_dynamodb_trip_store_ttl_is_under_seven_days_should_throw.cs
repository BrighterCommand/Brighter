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
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.Outbox.DynamoDB.V4;

namespace Paramore.Brighter.DynamoDB.V4.Tests.CircuitBreaker;

[Property("Category", "DynamoDB")]
public class DynamoDbTrippedTopicStoreTimeToLiveGuardTests
{
    private static readonly TimeSpan s_sevenDays = TimeSpan.FromDays(7);

    private readonly TrippedTopicStoreOperationCounter _requests = new();

    private AmazonDynamoDBClient UnreachableClient()
    {
        var client = new AmazonDynamoDBClient(
            new BasicAWSCredentials("FakeAccessKey", "FakeSecretKey"),
            new AmazonDynamoDBConfig { ServiceURL = "http://unreachable.invalid:1" });
        client.BeforeRequestEvent += (_, _) => _requests.Increment();
        return client;
    }

    [Test]
    public async Task When_the_dynamodb_trip_store_ttl_is_under_seven_days_should_throw()
    {
        // Arrange
        var client = UnreachableClient();
        var timeToLive = s_sevenDays - TimeSpan.FromSeconds(1);

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new DynamoDbTrippedTopicStore(client, timeToLive: timeToLive));

        // Assert
        await Assert.That(thrown).IsTypeOf<ConfigurationException>();
        await Assert.That(_requests.Count).IsEqualTo(0);
    }

    [Test]
    public async Task When_the_dynamodb_trip_store_ttl_is_exactly_seven_days_should_accept_it()
    {
        // Arrange
        var client = UnreachableClient();

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new DynamoDbTrippedTopicStore(client, timeToLive: s_sevenDays));

        // Assert
        await Assert.That(thrown).IsNull();
        await Assert.That(_requests.Count).IsEqualTo(0);
    }

    [Test]
    public async Task When_the_dynamodb_trip_store_has_no_ttl_should_accept_it()
    {
        // Arrange
        var client = UnreachableClient();

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new DynamoDbTrippedTopicStore(client, timeToLive: null));

        // Assert
        await Assert.That(thrown).IsNull();
        await Assert.That(_requests.Count).IsEqualTo(0);
    }
}

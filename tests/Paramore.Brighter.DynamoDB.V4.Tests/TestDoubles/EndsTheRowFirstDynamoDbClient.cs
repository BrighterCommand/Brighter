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
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;

namespace Paramore.Brighter.DynamoDB.V4.Tests.TestDoubles;

/// <summary>
/// A client that, once, marks a topic's trip row ended just before it forwards the end-expired update for that topic,
/// as another caller would between the store's scan and its update.
/// </summary>
public sealed class EndsTheRowFirstDynamoDbClient(string topic, long endedAtTicks)
    : AmazonDynamoDBClient(
        new BasicAWSCredentials("FakeAccessKey", "FakeSecretKey"),
        new AmazonDynamoDBConfig { ServiceURL = "http://localhost:8000" })
{
    private int _raced;

    public override async Task<UpdateItemResponse> UpdateItemAsync(UpdateItemRequest request, CancellationToken cancellationToken = default)
    {
        if (IsTheEndUpdateFor(topic, request) && Interlocked.Exchange(ref _raced, 1) == 0)
        {
            await base.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = request.TableName,
                Key = request.Key,
                UpdateExpression = "SET EndedAt = :other",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":other"] = new() { N = endedAtTicks.ToString() } }
            }, cancellationToken);
        }

        return await base.UpdateItemAsync(request, cancellationToken);
    }

    private static bool IsTheEndUpdateFor(string topic, UpdateItemRequest request) =>
        request.Key["Topic"].S == topic && request.UpdateExpression.StartsWith("SET EndedAt");
}

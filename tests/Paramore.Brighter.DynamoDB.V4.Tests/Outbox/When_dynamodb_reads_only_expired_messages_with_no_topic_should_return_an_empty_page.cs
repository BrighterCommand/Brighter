#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Outbox.DynamoDB.V4;

namespace Paramore.Brighter.DynamoDB.V4.Tests.Outbox;

[Property("Category", "DynamoDB")]
[NotInParallel("DynamoDBOutbox")]
public class DynamoDbOnlyExpiredWithNoTopicTests
{
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly RoutingKey _orders = new($"orders-{Uuid.New():N}");
    private readonly RequestContext _context = new();
    private string _tableName = "";

    [Test]
    public async Task When_dynamodb_reads_only_expired_messages_with_no_topic_should_return_an_empty_page()
    {
        //Arrange
        var outbox = new DynamoDbOutbox(Const.DynamoDbClient,
            new DynamoDbConfiguration(_tableName, timeout: Const.OUTBOX_TIMEOUT_IN_MILLISECONDS), _timeProvider);
        var outstanding = new Message(
            new MessageHeader(Id.Random(), _orders, MessageType.MT_EVENT, timeStamp: _timeProvider.GetUtcNow().AddHours(-1)),
            new MessageBody("body"));
        await outbox.AddAsync(outstanding, _context);
        var ordersWithoutAMaxAge = new Publication { Topic = _orders };
        var args = new Dictionary<string, object>
        {
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([ordersWithoutAMaxAge])
        };

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, args: args);

        //Assert
        await Assert.That(page).IsEmpty();
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync() => _tableName = await DynamoDbOutboxTable.CreateTableAsync(Const.DynamoDbClient);

    [After(HookType.Test)]
    public async Task DisposeAsync() => await DynamoDbOutboxTable.DeleteTableAsync(Const.DynamoDbClient, _tableName);
}

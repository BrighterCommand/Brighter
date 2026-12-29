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
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.MSSQL.Tests.TestDoubles;
using Paramore.Brighter.Outbox.MsSql;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.MSSQL.Tests.Outbox;

[Property("Category", "MSSQL")]
public class MsSqlExpiryExactTopicTests
{
    [Test]
    public async Task When_mssql_reads_only_a_topics_expired_messages_should_match_the_topic_exactly()
    {
        //Arrange
        await using var store = new MsSqlMessageIdOutboxStore(binary: false);
        await store.InitializeAsync();
        var outbox = new MsSqlOutbox(store.OutboxConfig);
        var context = new RequestContext();
        var expiredOnOrders = ExpiredMessage("orders");
        await outbox.AddAsync(expiredOnOrders, context);
        await outbox.AddAsync(ExpiredMessage("Orders"), context);
        var args = new Dictionary<string, object>
        {
            ["Topic"] = "orders",
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From(
                [new Publication { Topic = new RoutingKey("orders"), MaxAge = TimeSpan.FromMinutes(10) }])
        };

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context, args: args);

        //Assert
        await Assert.That(page.Select(message => message.Id)).IsEquivalentTo([expiredOnOrders.Id], CollectionOrdering.Matching);
    }

    private static Message ExpiredMessage(string topic) => new(
        new MessageHeader(Id.Random(), new RoutingKey(topic), MessageType.MT_COMMAND,
            timeStamp: DateTimeOffset.UtcNow.AddMinutes(-20)), new MessageBody("payload"));
}

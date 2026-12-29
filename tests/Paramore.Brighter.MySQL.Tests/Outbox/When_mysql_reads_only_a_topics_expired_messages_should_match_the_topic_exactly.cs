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
using MySqlConnector;
using Paramore.Brighter.Outbox.MySql;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.MySQL.Tests.Outbox;

[Property("Category", "MySQL")]
public class MySqlExpiryExactTopicTests
{
    private readonly RelationalDatabaseConfiguration _configuration = new(Const.DefaultConnectingString,
        databaseName: "brightertests",
        outBoxTableName: $"outbox_{Guid.NewGuid():N}");

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await using var connection = new MySqlConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = MySqlOutboxBuilder.GetDDL(_configuration.OutBoxTableName);
        await command.ExecuteNonQueryAsync();
    }

    [After(HookType.Test)]
    public async Task DisposeAsync()
    {
        await using var connection = new MySqlConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE IF EXISTS {_configuration.OutBoxTableName}";
        await command.ExecuteNonQueryAsync();
    }

    [Test]
    public async Task When_mysql_reads_only_a_topics_expired_messages_should_match_the_topic_exactly()
    {
        //Arrange
        var outbox = new MySqlOutbox(_configuration);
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

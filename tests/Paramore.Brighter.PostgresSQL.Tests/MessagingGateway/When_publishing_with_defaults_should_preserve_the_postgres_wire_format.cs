#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Text.Json;
using Npgsql;
using Paramore.Brighter.MessagingGateway.Postgres;
using Xunit;

namespace Paramore.Brighter.PostgresSQL.Tests.MessagingGateway;

public class DefaultPostgresWireFormatTests
{
    [Fact]
    public void When_publishing_with_defaults_should_preserve_the_postgres_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7", subject: "invoice"), new MessageBody("order placed"));
        message.Header.Bag["tenant"] = "north";

        var helper = new PostgresSqlTestHelper();
        helper.SetupDatabase();
        var config = helper.Configuration;
        var publication = new PostgresPublication { Topic = message.Header.Topic, MakeChannels = OnMissingChannel.Create };
        var factory = new PostgresMessageProducerFactory(new PostgresMessagingGatewayConnection(config), [publication]);
        using var producer = (IAmAMessageProducerSync)Assert.Single(factory.Create()).Value;
        using var db = new NpgsqlConnection(config.ConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        try
        {
            producer.Send(message);
            query.CommandText = $"SELECT content::text FROM \"{config.QueueStoreTable}\"";
            using var json = JsonDocument.Parse(Assert.IsType<string>(query.ExecuteScalar()));
            var root = json.RootElement;
            Assert.Equal("order placed", root.GetProperty("body").GetProperty("value").GetString());
            var header = root.GetProperty("header");
            Assert.Equal("order-42", header.GetProperty("messageId").GetString());
            Assert.Equal("batch-7", header.GetProperty("correlationId").GetString());
            Assert.Equal("north", header.GetProperty("bag").GetProperty("tenant").GetString());
            Assert.False(root.TryGetProperty("$brighter", out _));
        }
        finally
        {
            query.CommandText = $"DROP TABLE \"{config.QueueStoreTable}\"";
            query.ExecuteNonQuery();
        }
    }
}

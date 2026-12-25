#region Licence
/* The MIT License (MIT)
Copyright © 2026 Pratik C. Ghag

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
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.Outbox.Sqlite;
using Xunit;

namespace Paramore.Brighter.Sqlite.Tests.Outbox.Text;

[Trait("Category", "Sqlite")]
[Collection("SqliteTextOutbox")]
public class SqliteUnreadableOutboxRowTests : IAsyncLifetime
{
    private readonly RelationalDatabaseConfiguration _configuration = new(
        Configuration.ConnectionString,
        databaseName: "brightertests",
        outBoxTableName: $"table_{Uuid.New():N}",
        binaryMessagePayload: false);

    private readonly RequestContext _context = new();

    public async Task InitializeAsync()
    {
        await using var connection = new SqliteConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = SqliteOutboxBuilder.GetDDL(_configuration.OutBoxTableName);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await using var connection = new SqliteConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE IF EXISTS {_configuration.OutBoxTableName}";
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task When_an_outbox_row_has_unknown_message_type_should_skip_it_and_return_readable_rows()
    {
        // Arrange
        var outbox = new SqliteOutbox(_configuration);
        var topic = new RoutingKey($"unreadable-type-{Uuid.New():N}");
        var now = DateTimeOffset.UtcNow;
        var bad = NewMessage(topic, now.AddMinutes(-10));
        var good1 = NewMessage(topic, now.AddMinutes(-9));
        var good2 = NewMessage(topic, now.AddMinutes(-8));

        await outbox.AddAsync([bad, good1, good2], _context);
        await ExecuteUpdateAsync($"UPDATE {_configuration.OutBoxTableName} SET MessageType = 'MT_FUTURE' WHERE MessageId = $id", bad.Id.Value);

        var expectedIds = new[] { good1.Id, good2.Id }.OrderBy(id => id.Value).ToArray();

        // Act
        var outstandingSync = outbox.OutstandingMessages(TimeSpan.Zero, _context, pageSize: 10).Select(m => m.Id).ToArray();
        var outstandingAsync = (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: 10)).Select(m => m.Id).ToArray();
        var byIdsSync = outbox.Get([bad.Id, good1.Id, good2.Id], _context).Select(m => m.Id).ToArray();
        var byIdsAsync = (await outbox.GetAsync([bad.Id, good1.Id, good2.Id], _context)).Select(m => m.Id).ToArray();
        var pagedSync = outbox.Get(_context, pageSize: 10).Select(m => m.Id).ToArray();
        var pagedAsync = (await outbox.GetAsync(_context, pageSize: 10)).Select(m => m.Id).ToArray();

        // Assert
        Assert.Equal(expectedIds, outstandingSync.OrderBy(id => id.Value).Intersect(expectedIds).OrderBy(id => id.Value));
        Assert.Equal(2, outstandingSync.Length);
        Assert.Equal(2, outstandingAsync.Length);
        Assert.Equal(2, byIdsSync.Length);
        Assert.Equal(2, byIdsAsync.Length);
        Assert.Equal(2, pagedSync.Length);
        Assert.Equal(2, pagedAsync.Length);
        Assert.DoesNotContain(bad.Id, outstandingSync);
        Assert.DoesNotContain(bad.Id, outstandingAsync);

        // Single-row Get(Id) still throws explicitly for the corrupted row
        Assert.Throws<ArgumentException>(() => outbox.Get(bad.Id, _context));
        await Assert.ThrowsAsync<ArgumentException>(() => outbox.GetAsync(bad.Id, _context));
    }

    [Fact]
    public async Task When_an_outbox_row_has_corrupt_header_bag_should_skip_it_and_return_readable_rows()
    {
        // Arrange
        var outbox = new SqliteOutbox(_configuration);
        var topic = new RoutingKey($"unreadable-bag-{Uuid.New():N}");
        var now = DateTimeOffset.UtcNow;
        var bad = NewMessage(topic, now.AddMinutes(-10));
        var good = NewMessage(topic, now.AddMinutes(-9));

        await outbox.AddAsync([bad, good], _context);
        await ExecuteUpdateAsync($"UPDATE {_configuration.OutBoxTableName} SET HeaderBag = '{{not-valid-json' WHERE MessageId = $id", bad.Id.Value);

        // Act
        var outstandingSync = outbox.OutstandingMessages(TimeSpan.Zero, _context, pageSize: 10).ToArray();
        var outstandingAsync = (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: 10)).ToArray();

        // Assert
        Assert.Single(outstandingSync);
        Assert.Equal(good.Id, outstandingSync[0].Id);
        Assert.Single(outstandingAsync);
        Assert.Equal(good.Id, outstandingAsync[0].Id);

        Assert.Throws<JsonException>(() => outbox.Get(bad.Id, _context));
        await Assert.ThrowsAsync<JsonException>(() => outbox.GetAsync(bad.Id, _context));
    }

    [Fact]
    public async Task When_a_dispatched_outbox_row_is_unreadable_should_skip_it_for_archiving()
    {
        // Arrange
        var outbox = new SqliteOutbox(_configuration);
        var topic = new RoutingKey($"unreadable-dispatched-{Uuid.New():N}");
        var now = DateTimeOffset.UtcNow;
        var bad = NewMessage(topic, now.AddMinutes(-20));
        var good = NewMessage(topic, now.AddMinutes(-19));

        await outbox.AddAsync([bad, good], _context);
        await outbox.MarkDispatchedAsync([bad.Id, good.Id], _context, now.AddMinutes(-10));
        await ExecuteUpdateAsync($"UPDATE {_configuration.OutBoxTableName} SET MessageType = 'MT_FUTURE' WHERE MessageId = $id", bad.Id.Value);

        // Act
        var dispatchedSync = outbox.DispatchedMessages(TimeSpan.Zero, _context, pageSize: 10).ToArray();
        var dispatchedAsync = (await outbox.DispatchedMessagesAsync(TimeSpan.Zero, _context, pageSize: 10)).ToArray();

        // Assert
        Assert.Single(dispatchedSync);
        Assert.Equal(good.Id, dispatchedSync[0].Id);
        Assert.Single(dispatchedAsync);
        Assert.Equal(good.Id, dispatchedAsync[0].Id);
    }

    private async Task ExecuteUpdateAsync(string sql, string messageId)
    {
        await using var connection = new SqliteConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", messageId);
        await command.ExecuteNonQueryAsync();
    }

    private static Message NewMessage(RoutingKey topic, DateTimeOffset timeStamp) =>
        new(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, timeStamp: timeStamp), new MessageBody("{}"));
}

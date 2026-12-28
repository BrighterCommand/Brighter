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
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.PostgresSQL.Tests.Outbox.Text;

[Property("Category", "PostgresSql")]
[NotInParallel("PostgresTextOutbox")]
public class PostgresExpiredMessagePageTests
{
    private readonly PostgresTextOutboxProvider _outboxProvider = new();
    private readonly RequestContext _context = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => _outboxProvider.CreateStoreAsync();

    [After(HookType.Test)]
    public Task DisposeAsync() => _outboxProvider.DeleteStoreAsync([]);

    [Test]
    public async Task When_reading_more_expired_messages_than_a_page_should_return_the_oldest()
    {
        //Arrange
        var topic = new RoutingKey($"max-age-{Uuid.New():N}");
        var now = DateTimeOffset.UtcNow;
        var oldest = NewMessage(topic, now.AddMinutes(-30));
        var older = NewMessage(topic, now.AddMinutes(-29));
        var newest = NewMessage(topic, now.AddMinutes(-28));
        var outbox = _outboxProvider.CreateOutboxAsync();
        await outbox.AddAsync([newest, oldest, older], _context);
        var args = new Dictionary<string, object>
        {
            ["Topic"] = topic.Value,
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From(
                [new Publication { Topic = topic, MaxAge = TimeSpan.FromMinutes(10) }])
        };
        var expected = new[] { oldest.Id, older.Id };

        //Act
        var page = _outboxProvider.CreateOutbox()
            .OutstandingMessages(TimeSpan.Zero, _context, pageSize: 2, args: args)
            .ToArray();
        var pageAsync = (await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: 2, args: args))
            .ToArray();

        //Assert
        await Assert.That(OldestFirst(page)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(OldestFirst(pageAsync)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private static IEnumerable<Id> OldestFirst(IEnumerable<Message> messages) =>
        messages.OrderBy(message => message.Header.TimeStamp).Select(message => message.Id);

    private static Message NewMessage(RoutingKey topic, DateTimeOffset timeStamp) =>
        new(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, timeStamp: timeStamp), new MessageBody("{}"));
}

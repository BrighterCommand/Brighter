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
using Paramore.Brighter.Sqlite.Tests.Outbox.Text;

namespace Paramore.Brighter.Sqlite.Tests.Outbox;

[Property("Category", "Sqlite")]
public class SqliteOnlyExpiredWithNoTopicTests
{
    private readonly SqliteTextOutboxProvider _provider = new();
    private readonly RequestContext _context = new();

    [Test]
    public async Task When_sqlite_reads_only_expired_messages_with_no_topic_should_return_an_empty_page()
    {
        //Arrange
        var outbox = _provider.CreateOutboxAsync();
        await outbox.AddAsync(new Message(
            new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT, timeStamp: DateTimeOffset.UtcNow.AddHours(-1)),
            new MessageBody("body")), _context);
        var args = new Dictionary<string, object> { [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([]) };

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, args: args);

        //Assert
        await Assert.That(page).IsEmpty();
    }

    [Before(HookType.Test)]
    public Task InitializeAsync() => _provider.CreateStoreAsync();

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync([]);
}

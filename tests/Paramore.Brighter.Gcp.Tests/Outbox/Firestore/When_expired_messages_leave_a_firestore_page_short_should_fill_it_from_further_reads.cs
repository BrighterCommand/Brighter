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

namespace Paramore.Brighter.Gcp.Tests.Outbox.Firestore;

[Property("Category", "Firestore")]
[NotInParallel("FirestoreOutbox")]
public class FirestoreShortPageFurtherReadsTests : IDisposable
{
    private readonly FirestoreOutboxProvider _provider = new();
    private readonly RoutingKey _kept = new("kept");
    private readonly RoutingKey _expiring = new("expiring");
    private readonly RequestContext _context = new();

    public FirestoreShortPageFurtherReadsTests()
    {
        _provider.DeleteOutstandingCountStore();
    }

    [Test]
    public async Task When_expired_messages_leave_a_firestore_page_short_should_fill_it_from_further_reads()
    {
        //Arrange
        var outbox = _provider.CreateOutstandingCountStore();
        var now = DateTimeOffset.UtcNow;
        var k1 = MessageOn(_kept, now.AddMinutes(-1));
        var e1 = MessageOn(_expiring, now.AddHours(-2));
        var k2 = MessageOn(_kept, now.AddHours(-3));
        var k3 = MessageOn(_kept, now.AddHours(-4));
        var k4 = MessageOn(_kept, now.AddHours(-5));
        var k5 = MessageOn(_kept, now.AddHours(-6));
        await outbox.AddAsync([k1, e1, k2, k3, k4, k5], _context);
        var args = new Dictionary<string, object>
        {
            [OutboxMaxAges.ExcludeExpiredArgsKey] = OutboxMaxAges.From([new Publication { Topic = _expiring, MaxAge = TimeSpan.FromHours(1) }])
        };

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: 3, args: args);

        //Assert
        await Assert.That(page.Select(message => message.Id)).IsEquivalentTo([k1.Id, k2.Id, k3.Id], CollectionOrdering.Matching);
    }

    private static Message MessageOn(RoutingKey topic, DateTimeOffset timeStamp) =>
        new(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, timeStamp: timeStamp), new MessageBody("body"));

    public void Dispose()
    {
        _provider.DeleteOutstandingCountStore();
    }
}

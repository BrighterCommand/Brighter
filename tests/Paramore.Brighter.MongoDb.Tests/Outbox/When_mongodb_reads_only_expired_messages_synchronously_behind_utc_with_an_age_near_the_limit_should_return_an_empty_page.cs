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
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.Outbox;

[Property("Category", "MongoDB")]
public class MongoDbOnlyExpiredSynchronouslyBehindUtcTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly string _collectionName = $"Outbox{Uuid.New():N}";
    private readonly RoutingKey _orders = new($"orders-{Uuid.New():N}");
    private readonly RequestContext _context = new();

    [Test]
    public async Task When_mongodb_reads_only_expired_messages_synchronously_behind_utc_with_an_age_near_the_limit_should_return_an_empty_page()
    {
        //Arrange
        _clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("UTC-03", TimeSpan.FromHours(-3), "UTC-03", "UTC-03"));
        var outbox = new MongoDbOutbox(new MongoDbConfiguration(Const.Client, Const.DatabaseName)
        {
            Outbox = new MongoDbCollectionConfiguration { Name = _collectionName },
            TimeProvider = _clock
        });
        outbox.Add(new Message(
            new MessageHeader(Id.Random(), _orders, MessageType.MT_EVENT, timeStamp: _clock.GetUtcNow().AddHours(-1)),
            new MessageBody("body")), _context);
        var aMinuteShortOfTheLimit = _clock.GetUtcNow() - DateTimeOffset.MinValue - TimeSpan.FromMinutes(1);
        var args = new Dictionary<string, object>
        {
            ["Topic"] = _orders.Value,
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([new Publication { Topic = _orders, MaxAge = aMinuteShortOfTheLimit }])
        };

        //Act
        var page = outbox.OutstandingMessages(TimeSpan.Zero, _context, args: args);

        //Assert
        await Assert.That(page).IsEmpty();
    }

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public async Task DisposeAsync() => await Const.Client.GetDatabase(Const.DatabaseName).DropCollectionAsync(_collectionName);
}

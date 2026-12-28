using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class InMemoryOutboxOnlyExpiredTests
{
    [Test]
    public async Task When_in_memory_outbox_is_asked_for_only_expired_messages_should_return_only_that_topics_expired_messages()
    {
        //Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var maxAge = TimeSpan.FromMinutes(10);
        var outbox = new InMemoryOutbox(timeProvider);
        var context = new RequestContext();

        outbox.Add(NewMessage("o0", orders, timeProvider), context);
        outbox.Add(NewMessage("o1", orders, timeProvider), context);
        outbox.Add(NewMessage("p1", payments, timeProvider), context);
        timeProvider.Advance(TimeSpan.FromMinutes(5));
        outbox.Add(NewMessage("o2", orders, timeProvider), context);

        timeProvider.SetUtcNow(start + maxAge + TimeSpan.FromSeconds(1));
        outbox.MarkDispatched(new Id("o0"), context, timeProvider.GetUtcNow());

        var onlyExpiredOrders = new Dictionary<string, object>
        {
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([new Publication { Topic = orders, MaxAge = maxAge }])
        };

        //Act
        var expired = outbox.OutstandingMessages(TimeSpan.Zero, context, args: onlyExpiredOrders);

        //Assert
        await Assert.That(expired.Select(message => message.Id.Value)).IsEquivalentTo(["o1"], CollectionOrdering.Matching);
    }

    private static Message NewMessage(string id, RoutingKey topic, TimeProvider timeProvider) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
}

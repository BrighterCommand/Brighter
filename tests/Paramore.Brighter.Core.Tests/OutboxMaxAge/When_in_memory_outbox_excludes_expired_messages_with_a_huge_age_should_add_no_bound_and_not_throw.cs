using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class InMemoryOutboxExcludeExpiredWithHugeAgeTests
{
    [Fact]
    public void When_in_memory_outbox_excludes_expired_messages_with_a_huge_age_should_add_no_bound_and_not_throw()
    {
        //Arrange
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var paymentsMaxAge = TimeSpan.FromMinutes(10);
        var outbox = new InMemoryOutbox(timeProvider);
        var context = new RequestContext();

        outbox.Add(NewMessage("o1", orders, DateTimeOffset.MinValue.AddDays(1)), context);
        outbox.Add(NewMessage("p1", payments, start), context);

        timeProvider.SetUtcNow(start + paymentsMaxAge + TimeSpan.FromSeconds(1));
        var smallestAgeWhoseCutoffFallsBeforeTheEarliestTime = timeProvider.GetUtcNow() - DateTimeOffset.MinValue + TimeSpan.FromTicks(1);

        var excludeExpired = new Dictionary<string, object>
        {
            [OutboxMaxAges.ExcludeExpiredArgsKey] = OutboxMaxAges.From([
                new Publication { Topic = orders, MaxAge = smallestAgeWhoseCutoffFallsBeforeTheEarliestTime },
                new Publication { Topic = payments, MaxAge = paymentsMaxAge }
            ])
        };

        //Act
        IEnumerable<Message> page = [];
        var exception = Record.Exception(() =>
            page = outbox.OutstandingMessages(TimeSpan.Zero, context, args: excludeExpired));

        //Assert
        Assert.Null(exception);
        Assert.Equal(["o1"], page.Select(message => message.Id.Value));
    }

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset timeStamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: timeStamp),
            new MessageBody("{}"));
}

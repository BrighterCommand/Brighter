using System;
using System.Collections.Generic;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class InMemoryOutboxOnlyExpiredWithHugeAgeTests
{
    [Fact]
    public void When_in_memory_outbox_is_asked_for_only_expired_messages_with_a_huge_age_should_return_an_empty_page()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var outbox = new InMemoryOutbox(timeProvider);
        var context = new RequestContext();
        var smallestAgeWhoseCutoffFallsBeforeTheEarliestTime = timeProvider.GetUtcNow() - DateTimeOffset.MinValue + TimeSpan.FromTicks(1);
        outbox.Add(
            new Message(
                new MessageHeader(new Id("o1"), orders, MessageType.MT_EVENT, timeStamp: DateTimeOffset.MinValue.AddDays(1)),
                new MessageBody("{}")),
            context);

        var onlyExpiredWithHugeAge = new Dictionary<string, object>
        {
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([new Publication { Topic = orders, MaxAge = smallestAgeWhoseCutoffFallsBeforeTheEarliestTime }])
        };

        //Act
        IEnumerable<Message> page = [];
        var exception = Record.Exception(() =>
            page = outbox.OutstandingMessages(TimeSpan.Zero, context, args: onlyExpiredWithHugeAge));

        //Assert
        Assert.Null(exception);
        Assert.Empty(page);
    }
}

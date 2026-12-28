using System;
using System.Collections.Generic;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class InMemoryOutboxOnlyExpiredOfTwoTopicsTests
{
    [Test]
    public async Task When_in_memory_outbox_is_asked_for_only_expired_messages_of_two_topics_should_throw()
    {
        //Arrange
        var outbox = new InMemoryOutbox(new FakeTimeProvider());
        var onlyExpiredOfTwoTopics = new Dictionary<string, object>
        {
            [OutboxMaxAges.OnlyExpiredArgsKey] = OutboxMaxAges.From([
                new Publication { Topic = new RoutingKey("orders"), MaxAge = TimeSpan.FromMinutes(10) },
                new Publication { Topic = new RoutingKey("payments"), MaxAge = TimeSpan.FromMinutes(10) }
            ])
        };

        //Act
        var exception = TestExceptionRecorder.Capture(() =>
            outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext(), args: onlyExpiredOfTwoTopics));

        //Assert
        await Assert.That(exception).IsTypeOf<ArgumentException>();
    }
}

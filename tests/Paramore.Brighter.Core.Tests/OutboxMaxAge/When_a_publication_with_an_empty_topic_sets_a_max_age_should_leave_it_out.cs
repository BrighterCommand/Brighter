using System;
using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesEmptyTopicTests
{
    [Test]
    public async Task When_a_publication_with_an_empty_topic_sets_a_max_age_should_leave_it_out()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var publications = new[]
        {
            new Publication { Topic = RoutingKey.Empty, MaxAge = TimeSpan.FromMinutes(5) },
            new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }
        };

        //Act
        var maxAges = OutboxMaxAges.From(publications);

        //Assert
        await Assert.That(maxAges.ByTopic).IsEquivalentTo(new Dictionary<RoutingKey, TimeSpan> { [orders] = TimeSpan.FromMinutes(10) });
    }
}

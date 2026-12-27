using System;
using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesMixedLimitTests
{
    [Test]
    public async Task When_a_topic_mixes_a_positive_max_age_with_no_limit_should_keep_the_positive_age()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var publications = new[]
        {
            new Publication { Topic = orders, Type = new CloudEventsType("order.created"), MaxAge = TimeSpan.FromMinutes(10) },
            new Publication { Topic = orders, Type = new CloudEventsType("order.cancelled"), MaxAge = TimeSpan.Zero },
            new Publication { Topic = orders, Type = new CloudEventsType("order.shipped"), MaxAge = null }
        };

        //Act
        var maxAges = OutboxMaxAges.From(publications);

        //Assert
        await Assert.That(maxAges.ByTopic).IsEquivalentTo(new Dictionary<RoutingKey, TimeSpan> { [orders] = TimeSpan.FromMinutes(10) });
        await Assert.That(maxAges.IsEmpty).IsFalse();
    }
}

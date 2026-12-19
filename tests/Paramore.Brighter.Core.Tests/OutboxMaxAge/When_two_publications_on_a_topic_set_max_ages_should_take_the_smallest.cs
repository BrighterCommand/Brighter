using System;
using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesSmallestPerTopicTests
{
    [Fact]
    public void When_two_publications_on_a_topic_set_max_ages_should_take_the_smallest()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var publications = new[]
        {
            new Publication { Topic = orders, Type = new CloudEventsType("order.created"), MaxAge = TimeSpan.FromMinutes(10) },
            new Publication { Topic = orders, Type = new CloudEventsType("order.cancelled"), MaxAge = TimeSpan.FromMinutes(5) },
            new Publication { Topic = orders, Type = new CloudEventsType("order.shipped"), MaxAge = TimeSpan.FromMinutes(20) },
            new Publication { Topic = payments, MaxAge = TimeSpan.FromMinutes(30) }
        };

        //Act
        var maxAges = OutboxMaxAges.From(publications);

        //Assert
        Assert.Equal(
            new Dictionary<RoutingKey, TimeSpan>
            {
                [orders] = TimeSpan.FromMinutes(5),
                [payments] = TimeSpan.FromMinutes(30)
            },
            maxAges.ByTopic);
    }
}

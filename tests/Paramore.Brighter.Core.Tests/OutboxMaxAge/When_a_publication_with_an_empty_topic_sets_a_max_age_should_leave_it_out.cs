using System;
using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesEmptyTopicTests
{
    [Fact]
    public void When_a_publication_with_an_empty_topic_sets_a_max_age_should_leave_it_out()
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
        Assert.Equal(new Dictionary<RoutingKey, TimeSpan> { [orders] = TimeSpan.FromMinutes(10) }, maxAges.ByTopic);
    }
}

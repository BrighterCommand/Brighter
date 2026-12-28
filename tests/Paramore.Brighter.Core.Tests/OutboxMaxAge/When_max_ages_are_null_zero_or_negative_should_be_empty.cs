using System;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesNoLimitTests
{
    [Test]
    public async Task When_max_ages_are_null_zero_or_negative_should_be_empty()
    {
        //Arrange
        var publications = new[]
        {
            new Publication { Topic = new RoutingKey("orders"), MaxAge = null },
            new Publication { Topic = new RoutingKey("payments"), MaxAge = TimeSpan.Zero },
            new Publication { Topic = new RoutingKey("invoices"), MaxAge = TimeSpan.FromMinutes(-1) }
        };

        //Act
        var maxAges = OutboxMaxAges.From(publications);

        //Assert
        await Assert.That(maxAges.ByTopic).IsEmpty();
        await Assert.That(maxAges.IsEmpty).IsTrue();
    }
}

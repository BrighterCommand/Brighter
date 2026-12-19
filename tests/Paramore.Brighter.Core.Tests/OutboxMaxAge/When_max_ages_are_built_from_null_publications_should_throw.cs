using System;
using System.Collections.Generic;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesNullPublicationsTests
{
    [Fact]
    public void When_max_ages_are_built_from_null_publications_should_throw()
    {
        //Arrange
        IEnumerable<Publication> publications = null!;

        //Act
        var exception = Record.Exception(() => OutboxMaxAges.From(publications));

        //Assert
        Assert.IsType<ArgumentNullException>(exception);
    }
}

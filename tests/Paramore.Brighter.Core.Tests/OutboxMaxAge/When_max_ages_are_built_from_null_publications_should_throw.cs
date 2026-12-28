using System;
using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

public class OutboxMaxAgesNullPublicationsTests
{
    [Test]
    public async Task When_max_ages_are_built_from_null_publications_should_throw()
    {
        //Arrange
        IEnumerable<Publication> publications = null!;

        //Act
        var exception = TestExceptionRecorder.Capture(() => OutboxMaxAges.From(publications));

        //Assert
        await Assert.That(exception).IsTypeOf<ArgumentNullException>();
    }
}

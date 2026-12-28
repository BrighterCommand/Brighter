#region Licence

/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion


using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;

/// <summary>
/// <see cref="TrippedTopicStoreAudit"/> over synthetic inputs, because the real tree holds no
/// failure cases to assert.
/// </summary>
public class SyntheticTrippedTopicStoreAuditTests
{
    [Test]
    public async Task When_auditing_synthetic_trip_store_configuration_should_report_unconfigured_and_doubly_configured_outboxes()
    {
        // Arrange
        var outboxDirectories = new[]
        {
            "Paramore.Brighter.Outbox.A",
            "Paramore.Brighter.Outbox.DynamoDB",
            "Paramore.Brighter.Outbox.DynamoDB.V4",
            "Paramore.Brighter.Outbox.Hosting"
        };
        var configuredStoreTypes = new[]
        {
            "Paramore.Brighter.Outbox.DynamoDB.V4.X",
            "Paramore.Brighter.Outbox.A.Y",
            "Paramore.Brighter.Outbox.A.Y"
        };

        // Act
        var audit = TrippedTopicStoreAudit.Of(outboxDirectories, configuredStoreTypes);

        // Assert
        await Assert.That(audit.Unconfigured).IsEquivalentTo(new[] { "Paramore.Brighter.Outbox.DynamoDB" }, CollectionOrdering.Matching);
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEquivalentTo(new[] { "Paramore.Brighter.Outbox.A" }, CollectionOrdering.Matching);
    }
}

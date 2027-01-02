#region Licence

/* The MIT License (MIT)
Copyright © 2026 Pratik C. Ghag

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

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;

public class TrippedTopicStoreAuditPrecedenceTests
{
    [Test]
    public async Task When_singular_and_plural_name_the_same_outbox_should_count_only_singular()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            TrippedTopicStore = new TrippedTopicStoreConfiguration
            {
                StoreType = "Paramore.Brighter.Outbox.A.StoreA"
            },
            TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["Primary"] = new()
                {
                    StoreType = "Paramore.Brighter.Outbox.A.StoreA"
                }
            }
        };

        // Act
        var audit = TrippedTopicStoreAudit.Of(["Paramore.Brighter.Outbox.A"], [configuration]);

        // Assert
        await Assert.That(audit.Unconfigured).IsEmpty();
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEmpty();
    }

    [Test]
    public async Task When_singular_and_plural_name_different_outboxes_should_ignore_plural_like_generator()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "Sample.Tests",
            DestinationFolder = Path.Combine(Path.GetTempPath(), "TrippedTopicStoreAuditPrecedenceTests"),
            TrippedTopicStore = new TrippedTopicStoreConfiguration
            {
                StoreType = "Paramore.Brighter.Outbox.A.StoreA",
                StoreProvider = "ProviderA"
            },
            TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["Secondary"] = new()
                {
                    StoreType = "Paramore.Brighter.Outbox.B.StoreB",
                    StoreProvider = "ProviderB"
                }
            }
        };
        var generator = new Generators.TrippedTopicStoreGenerator(
            NullLogger<Generators.TrippedTopicStoreGenerator>.Instance);

        // Act
        var audit = TrippedTopicStoreAudit.Of(
            ["Paramore.Brighter.Outbox.A", "Paramore.Brighter.Outbox.B"],
            [configuration]);
        var plannedPaths = generator.Plan(configuration)
            .Select(file => Path.GetRelativePath(configuration.DestinationFolder, file.DestinationPath)
                .Replace('\\', '/'))
            .ToList();

        // Assert
        await Assert.That(audit.Unconfigured)
            .IsEquivalentTo(["Paramore.Brighter.Outbox.B"], CollectionOrdering.Matching);
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEmpty();
        await Assert.That(plannedPaths).IsNotEmpty();
        await Assert.That(plannedPaths.All(path => path.StartsWith("CircuitBreaker/Generated/TrippedTopics/"))).IsTrue();
        await Assert.That(plannedPaths.Any(path => path.StartsWith("CircuitBreaker/Secondary/"))).IsFalse();
    }

    [Test]
    public async Task When_only_plural_is_configured_should_count_every_plural_entry()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            TrippedTopicStore = null,
            TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["First"] = new()
                {
                    StoreType = "Paramore.Brighter.Outbox.A.StoreA"
                },
                ["Second"] = new()
                {
                    StoreType = "Paramore.Brighter.Outbox.B.StoreB"
                }
            }
        };

        // Act
        var audit = TrippedTopicStoreAudit.Of(
            ["Paramore.Brighter.Outbox.A", "Paramore.Brighter.Outbox.B"],
            [configuration]);

        // Assert
        await Assert.That(audit.Unconfigured).IsEmpty();
        await Assert.That(audit.ConfiguredMoreThanOnce).IsEmpty();
    }
}

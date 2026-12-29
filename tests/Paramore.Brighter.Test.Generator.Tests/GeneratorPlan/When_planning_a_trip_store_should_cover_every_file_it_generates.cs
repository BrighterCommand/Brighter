#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;
using Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratorPlan;

public class TripStorePlanCoverageTests : IDisposable
{
    private const string TRIP_STORE_CONFIGURATION =
        """
        {
          "Namespace": "Sample.Tests",
          "TrippedTopicStore": {
            "StoreType": "Sample.SampleTrippedTopicStore",
            "StoreProvider": "Sample.Tests.SampleTrippedTopicStoreProvider",
            "Category": "Sample",
            "CollectionName": "SampleTrippedTopicStore"
          }
        }
        """;

    private readonly string _root;
    private readonly string _destination;

    public TripStorePlanCoverageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"TripStorePlanCoverage_{Guid.NewGuid()}");
        _destination = Path.Combine(_root, "destination");
        Directory.CreateDirectory(_destination);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_planning_a_trip_store_should_cover_every_file_it_generates(bool named)
    {
        // Arrange
        var configuration = new TestConfiguration { Namespace = "Sample.Tests", DestinationFolder = _destination };
        if (named)
        {
            configuration.TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["Firestore"] = new(),
                ["Spanner"] = new(),
            };
        }
        else
        {
            configuration.TrippedTopicStore = new TrippedTopicStoreConfiguration();
        }

        var generator = new Generators.TrippedTopicStoreGenerator(
            NullLogger<Generators.TrippedTopicStoreGenerator>.Instance);

        // Act
        var planned = generator.Plan(configuration)
            .Select(file => Path.GetFullPath(file.DestinationPath))
            .Order()
            .ToArray();
        await generator.GenerateAsync(configuration);
        var written = Directory.EnumerateFiles(_destination, "*", SearchOption.AllDirectories)
            .Select(Path.GetFullPath)
            .Order()
            .ToArray();

        // Assert
        await Assert.That(planned).IsNotEmpty();
        await Assert.That(planned).IsEquivalentTo(written, CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_auditing_a_tree_with_a_trip_store_should_expect_its_generated_files()
    {
        // Arrange
        var testsRoot = Path.Combine(_root, "tests");
        var projectFolder = Path.Combine(testsRoot, "Sample.Tests");
        Directory.CreateDirectory(projectFolder);
        File.WriteAllText(Path.Combine(projectFolder, TestConfigurationLoader.ConfigurationFileName), TRIP_STORE_CONFIGURATION);

        // Act
        var audit = GeneratedTreeAudit.Of(testsRoot);

        // Assert
        var providerInterface = Path.GetFullPath(Path.Combine(
            projectFolder, "CircuitBreaker", "Generated", "TrippedTopics", "IAmATrippedTopicStoreProvider.cs"));
        await Assert.That(audit.Missing).Contains(providerInterface);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}

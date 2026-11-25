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
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.TrippedTopicStoreGenerator;

public class NamedTripStoreGenerationTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly ILogger<Generators.TrippedTopicStoreGenerator> _logger;

    public NamedTripStoreGenerationTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"TrippedTopicStoreGeneratorTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.TrippedTopicStoreGenerator>();
    }

    [Fact]
    public async Task When_generating_with_named_trip_stores_should_render_each_into_its_own_folder()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "My.Tests",
            DestinationFolder = _testDirectory,
            TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["Firestore"] = new() { StoreType = "My.Firestore.Store", StoreProvider = "My.Tests.FirestoreProvider" },
                ["Spanner"] = new() { StoreType = "My.Spanner.Store", StoreProvider = "My.Tests.SpannerProvider" },
            },
        };
        var generator = new Generators.TrippedTopicStoreGenerator(_logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        foreach (var name in new[] { "Firestore", "Spanner" })
        {
            var providerInterface = Path.Combine(
                _testDirectory, "CircuitBreaker", name, "Generated", "TrippedTopics", "IAmATrippedTopicStoreProvider.cs");

            Assert.True(File.Exists(providerInterface), $"{name} should render the provider interface into its own folder");
            Assert.Contains(
                $"namespace My.Tests.CircuitBreaker.{name}.TrippedTopics;",
                await File.ReadAllTextAsync(providerInterface));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}

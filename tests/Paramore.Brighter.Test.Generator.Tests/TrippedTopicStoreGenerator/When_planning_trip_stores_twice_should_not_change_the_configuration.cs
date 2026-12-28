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
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.TrippedTopicStoreGenerator;

public class TripStoreConfigurationPurityTests : IDisposable
{
    private readonly string _testDirectory;

    public TripStoreConfigurationPurityTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"TrippedTopicStoreGeneratorTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);
    }

    [Test]
    public async Task When_generating_trip_stores_twice_should_not_change_the_configuration()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "My.Tests",
            DestinationFolder = _testDirectory,
            TrippedTopicStore = new TrippedTopicStoreConfiguration(),
        };
        var namedConfiguration = new TestConfiguration
        {
            Namespace = "My.Tests",
            DestinationFolder = _testDirectory,
            TrippedTopicStores = new Dictionary<string, TrippedTopicStoreConfiguration>
            {
                ["Firestore"] = new(),
            },
        };
        var generator = new Generators.TrippedTopicStoreGenerator(
            NullLogger<Generators.TrippedTopicStoreGenerator>.Instance);

        // Act
        await generator.GenerateAsync(configuration);
        await generator.GenerateAsync(configuration);
        await generator.GenerateAsync(namedConfiguration);
        await generator.GenerateAsync(namedConfiguration);

        // Assert
        await Assert.That(configuration.TrippedTopicStore.Namespace).IsNull();
        await Assert.That(configuration.TrippedTopicStore.Prefix).IsEqualTo(string.Empty);
        await Assert.That(namedConfiguration.TrippedTopicStores["Firestore"].Namespace).IsNull();
        await Assert.That(namedConfiguration.TrippedTopicStores["Firestore"].Prefix).IsEqualTo(string.Empty);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}

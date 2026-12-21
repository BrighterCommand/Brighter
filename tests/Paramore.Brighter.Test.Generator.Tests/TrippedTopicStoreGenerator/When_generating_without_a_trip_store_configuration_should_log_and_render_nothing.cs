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
using System.IO;
using System.Threading.Tasks;
using Paramore.Brighter.Test.Generator.Configuration;
using Paramore.Brighter.Test.Generator.Tests.TestDoubles;

namespace Paramore.Brighter.Test.Generator.Tests.TrippedTopicStoreGenerator;

public class NoTripStoreGenerationTests : IDisposable
{
    private readonly string _testDirectory;

    public NoTripStoreGenerationTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"TrippedTopicStoreGeneratorTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);
    }

    [Test]
    public async Task When_generating_without_a_trip_store_configuration_should_log_and_render_nothing()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "My.Tests",
            DestinationFolder = _testDirectory,
            Outbox = new OutboxConfiguration { Transaction = "SqlTransaction", OutboxProvider = "MsSqlOutbox" },
        };
        var logger = new RecordingLogger<Generators.TrippedTopicStoreGenerator>();
        var generator = new Generators.TrippedTopicStoreGenerator(logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        await Assert.That(Directory.Exists(Path.Combine(_testDirectory, "CircuitBreaker"))).IsFalse();
        await Assert.That(logger.Messages).Contains(message => message.Contains("No trip store configured"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}

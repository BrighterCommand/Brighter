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
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.TrippedTopicStoreGenerator;

public class SingleTripStoreProviderInterfaceGenerationTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly ILogger<Generators.TrippedTopicStoreGenerator> _logger;

    public SingleTripStoreProviderInterfaceGenerationTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"TrippedTopicStoreGeneratorTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.TrippedTopicStoreGenerator>();
    }

    [Test]
    public async Task When_generating_with_a_single_trip_store_should_render_the_provider_interface_into_the_circuit_breaker_folder()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "My.Tests",
            DestinationFolder = _testDirectory,
            TrippedTopicStore = new TrippedTopicStoreConfiguration
            {
                StoreType = "Paramore.Brighter.Outbox.MsSql.MsSqlTrippedTopicStore",
                StoreProvider = "My.Tests.CircuitBreaker.MsSqlTrippedTopicStoreProvider",
                Category = "MSSQL",
                CollectionName = "MSSQLTrippedTopicStore",
            },
        };
        var generator = new Generators.TrippedTopicStoreGenerator(_logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var providerInterface = Path.Combine(
            _testDirectory, "CircuitBreaker", "Generated", "TrippedTopics", "IAmATrippedTopicStoreProvider.cs");

        await Assert.That(File.Exists(providerInterface)).IsTrue().Because("a single trip store should render the provider interface");

        var rendered = await File.ReadAllTextAsync(providerInterface);

        await Assert.That(rendered).Contains("namespace My.Tests.CircuitBreaker.TrippedTopics;");
        await Assert.That(rendered).Contains("interface IAmATrippedTopicStoreProvider");
        await Assert.That(rendered).Contains("CreateStoreAsync()");
        await Assert.That(rendered).Contains("CreateStoreOverTheSameTable()");
        await Assert.That(rendered).Contains("CreateCountingStoreAsync(TrippedTopicStoreOperationCounter");
        await Assert.That(rendered).Contains("CountRowsAsync()");
        await Assert.That(rendered).Contains("PrepareCancellationAsync(TimeSpan holdFor)");
        await Assert.That(rendered).Contains("DeleteStoreAsync()");
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}

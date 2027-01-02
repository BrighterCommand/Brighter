#region Licence

/* The MIT License (MIT)
Copyright © 2027 Ahmed Shaban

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
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.MessagingGatewayGenerator;

public class SingleGatewayNamespaceTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger = NullLogger<Generators.MessagingGatewayGenerator>.Instance;

    public SingleGatewayNamespaceTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"SingleGatewayNamespaceTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);
    }

    [Test]
    public async Task When_a_single_gateway_has_a_prefix_should_dot_qualify_the_namespace()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "MyApp.Tests",
            DestinationFolder = _testDirectory,
            MessageBuilder = "TestMessageBuilder",
            MessageAssertion = "TestMessageAssertion",
            MessagingGateway = new MessagingGatewayConfiguration
            {
                Prefix = "Foo",
                MessageGatewayProvider = "TestProvider",
                Publication = "Publication",
                Subscription = "Subscription",
            }
        };
        var generator = new Generators.MessagingGatewayGenerator(_logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var namespaces = ReadGeneratedNamespaces("MessagingGateway", "Foo", "Generated");

        await Assert.That(namespaces).IsNotEmpty();
        await Assert.That(namespaces.Where(ns => !IsWithin(ns, "MyApp.Tests.MessagingGateway.Foo"))).IsEmpty().Because("the namespace should match the folder the prefix names");
    }

    [Test]
    public async Task When_a_single_gateway_has_no_prefix_should_not_add_a_namespace_segment()
    {
        // Arrange
        var configuration = new TestConfiguration
        {
            Namespace = "MyApp.Tests",
            DestinationFolder = _testDirectory,
            MessageBuilder = "TestMessageBuilder",
            MessageAssertion = "TestMessageAssertion",
            MessagingGateway = new MessagingGatewayConfiguration
            {
                MessageGatewayProvider = "TestProvider",
                Publication = "Publication",
                Subscription = "Subscription",
            }
        };
        var generator = new Generators.MessagingGatewayGenerator(_logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var namespaces = ReadGeneratedNamespaces("MessagingGateway", "Generated");

        await Assert.That(namespaces).IsNotEmpty();
        await Assert.That(namespaces.Where(ns => !IsWithin(ns, "MyApp.Tests.MessagingGateway"))).IsEmpty().Because("an unprefixed gateway has no folder segment to qualify");
    }

    private string[] ReadGeneratedNamespaces(params string[] folder) =>
        Directory
            .EnumerateFiles(Path.Combine([_testDirectory, .. folder]), "*.cs", SearchOption.AllDirectories)
            .Select(file => File.ReadLines(file).Single(line => line.StartsWith("namespace ", StringComparison.Ordinal)))
            .Select(line => line["namespace ".Length..].TrimEnd(';', ' '))
            .ToArray();

    private static bool IsWithin(string generated, string expected) =>
        generated == expected || generated.StartsWith($"{expected}.", StringComparison.Ordinal);

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}

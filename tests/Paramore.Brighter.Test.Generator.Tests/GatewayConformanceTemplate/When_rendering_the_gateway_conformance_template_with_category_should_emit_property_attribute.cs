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

#nullable enable

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.GatewayConformanceTemplate;

public class WhenRenderingTheGatewayConformanceTemplateWithCategoryShouldEmitPropertyAttribute : IDisposable
{
    private readonly string _outputDirectory;
    private readonly string _outputPath;

    public WhenRenderingTheGatewayConformanceTemplateWithCategoryShouldEmitPropertyAttribute()
    {
        _outputDirectory = Path.Combine(Path.GetTempPath(), $"GatewayConformanceCategoryTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_outputDirectory);
        _outputPath = Path.Combine(_outputDirectory, "output.cs");
    }

    [Test]
    public async Task When_rendering_the_gateway_conformance_template_with_category_should_emit_property_attribute()
    {
        // Arrange
        var templatePath = LocateTemplatePath();
        var configuration = new GatewayConformanceConfiguration
        {
            Namespace = "MyApp.Tests",
            SubscriptionType = "Ns.Root",
            Category = "RMQ"
        };
        var parser = new Generator.Parser();
        var context = new Generator.ParseContext(templatePath, _outputPath, configuration);

        // Act
        await parser.ParseAsync(context);

        // Assert
        var result = await File.ReadAllTextAsync(_outputPath);
        await Assert.That(result).Contains("[Property(\"Category\", \"RMQ\")]" + Environment.NewLine + "public class GatewayChannelFactoryDeclarationTests");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task When_rendering_the_gateway_conformance_template_without_category_should_omit_property_attribute(
        string? category)
    {
        // Arrange
        var templatePath = LocateTemplatePath();
        var configuration = new GatewayConformanceConfiguration
        {
            Namespace = "MyApp.Tests",
            SubscriptionType = "Ns.Root",
            Category = category
        };
        var parser = new Generator.Parser();
        var context = new Generator.ParseContext(templatePath, _outputPath, configuration);

        // Act
        await parser.ParseAsync(context);

        // Assert
        var result = await File.ReadAllTextAsync(_outputPath);
        await Assert.That(result).DoesNotContain("[Property(\"Category\"");
        await Assert.That(result).Contains(
            "namespace MyApp.Tests.MessagingGateway.Generated.Conformance;" + Environment.NewLine
            + Environment.NewLine
            + "public class GatewayChannelFactoryDeclarationTests");
    }

    [Test]
    public async Task When_generating_gateway_conformance_with_category_should_emit_property_attribute()
    {
        // Arrange
        var configurationPath = Path.Combine(_outputDirectory, TestConfigurationLoader.ConfigurationFileName);
        await File.WriteAllTextAsync(configurationPath, JsonSerializer.Serialize(new
        {
            Namespace = "Sample.Tests",
            GatewayConformance = new
            {
                SubscriptionType = "Sample.RootSubscription",
                Category = "RMQ"
            }
        }));
        var configuration = TestConfigurationLoader.Load(configurationPath, _outputDirectory)!;
        var generator = new Generators.GatewayConformanceGenerator(
            NullLoggerFactory.Instance.CreateLogger<Generators.GatewayConformanceGenerator>());

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var outputPath = Path.Combine(_outputDirectory, "MessagingGateway", "Generated", "Conformance",
            "When_sweeping_the_gateway_assembly_should_find_no_invalid_channel_factory_declaration.cs");
        var output = await File.ReadAllTextAsync(outputPath);
        await Assert.That(output).Contains("[Property(\"Category\", \"RMQ\")]" + Environment.NewLine + "public class GatewayChannelFactoryDeclarationTests");
        await Assert.That(configuration.GatewayConformance!.Category).IsEqualTo("RMQ");
    }

    private static string LocateTemplatePath()
    {
        var repositoryRoot = TestRepository.FindRepoRoot();
        return Path.Combine(
            repositoryRoot, "tools", "Paramore.Brighter.Test.Generator", "Templates", "GatewayConformance",
            "When_sweeping_the_gateway_assembly_should_find_no_invalid_channel_factory_declaration.cs.liquid");
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, true);
        }
    }
}

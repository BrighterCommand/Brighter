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

using System;
using System.IO;

using Loader = Paramore.Brighter.Test.Generator.Configuration.TestConfigurationLoader;

namespace Paramore.Brighter.Test.Generator.Tests.ConfigurationLoader;

/// <summary>
/// Pins that a relative destination folder resolves against the configuration file's own folder.
/// </summary>
/// <remarks>
/// The generator and the generated-tree audit run from different directories, so a folder left
/// relative would name two different folders depending on who read it, and the audit would report a
/// project's whole tree as orphaned. The configuration's own folder is the one base both agree on.
/// </remarks>
public class DestinationFolderResolutionTests : IDisposable
{
    private readonly string _projectFolder =
        Path.Combine(Path.GetTempPath(), $"LoaderTests_{Guid.NewGuid()}");

    public DestinationFolderResolutionTests() => Directory.CreateDirectory(_projectFolder);

    [Test]
    public async System.Threading.Tasks.Task When_a_configuration_names_a_relative_destination_folder_should_resolve_it_against_the_default()
    {
        // Arrange
        var configurationFile = WriteConfiguration("""
            {
              "Namespace": "Sample.Tests",
              "DestinationFolder": "../Sibling.Tests"
            }
            """);

        // Act
        var configuration = Loader.Load(configurationFile, defaultDestinationFolder: _projectFolder);

        // Assert
        await Assert.That(configuration).IsNotNull();
        await Assert.That(configuration.DestinationFolder).IsEqualTo(Path.GetFullPath(Path.Combine(_projectFolder, "..", "Sibling.Tests")));
    }

    [Test]
    public async System.Threading.Tasks.Task When_the_default_folder_is_not_the_configurations_own_folder_should_resolve_against_the_configuration()
    {
        var configurationFile = WriteConfiguration("""
            {
              "Namespace": "Sample.Tests",
              "DestinationFolder": "../Sibling.Tests"
            }
            """);
        // Nested inside the project folder rather than beside it: two sibling temp folders both
        // resolve "../Sibling.Tests" to the same place, so a test using one would pass either way
        var elsewhere = Path.Combine(_projectFolder, "nested", "deeper");

        // Act
        var configuration = Loader.Load(configurationFile, defaultDestinationFolder: elsewhere);

        // Assert
        await Assert.That(configuration).IsNotNull();
        await Assert.That(configuration.DestinationFolder).IsEqualTo(Path.GetFullPath(Path.Combine(_projectFolder, "..", "Sibling.Tests")));
    }

    [Test]
    public async System.Threading.Tasks.Task When_the_default_folder_is_relative_should_still_return_an_absolute_folder()
    {
        // Arrange
        var configurationFile = WriteConfiguration("""
            {
              "Namespace": "Sample.Tests"
            }
            """);

        // Act
        var configuration = Loader.Load(configurationFile, defaultDestinationFolder: "relative/output");

        // Assert
        await Assert.That(configuration).IsNotNull();
        await Assert.That(Path.IsPathRooted(configuration.DestinationFolder)).IsTrue();
        await Assert.That(configuration.DestinationFolder).IsEqualTo(Path.GetFullPath("relative/output"));
    }

    [Test]
    public async System.Threading.Tasks.Task When_a_configuration_names_no_destination_folder_should_use_the_default()
    {
        // Arrange
        var configurationFile = WriteConfiguration("""
            {
              "Namespace": "Sample.Tests"
            }
            """);

        // Act
        var configuration = Loader.Load(configurationFile, defaultDestinationFolder: _projectFolder);

        // Assert
        await Assert.That(configuration).IsNotNull();
        await Assert.That(configuration.DestinationFolder).IsEqualTo(_projectFolder);
    }

    [Test]
    public async System.Threading.Tasks.Task When_a_configuration_names_an_absolute_destination_folder_should_keep_it()
    {
        // Arrange
        var elsewhere = Path.Combine(Path.GetTempPath(), $"LoaderTestsElsewhere_{Guid.NewGuid()}");
        var configurationFile = WriteConfiguration($$"""
            {
              "Namespace": "Sample.Tests",
              "DestinationFolder": {{System.Text.Json.JsonSerializer.Serialize(elsewhere)}}
            }
            """);

        // Act
        var configuration = Loader.Load(configurationFile, defaultDestinationFolder: _projectFolder);

        // Assert
        await Assert.That(configuration).IsNotNull();
        await Assert.That(configuration.DestinationFolder).IsEqualTo(Path.GetFullPath(elsewhere));
    }

    private string WriteConfiguration(string json)
    {
        var configurationFile = Path.Combine(_projectFolder, Loader.ConfigurationFileName);
        File.WriteAllText(configurationFile, json);
        return configurationFile;
    }

    public void Dispose()
    {
        if (Directory.Exists(_projectFolder))
        {
            Directory.Delete(_projectFolder, recursive: true);
        }
    }
}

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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.GeneratedFileAudit;

internal static class AuditSupport
{
    // Exact equality, not a prefix match: under a prefix, DynamoDB.V4's types would also name DynamoDB.
    public static Dictionary<string, int> ExactNamespaceNamingCount(
        IEnumerable<string> candidates, IEnumerable<string> namingTypes)
    {
        var namingCount = candidates
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(candidate => candidate, _ => 0, StringComparer.Ordinal);

        foreach (var namingType in namingTypes)
        {
            var named = ContainingNamespace(namingType);
            if (namingCount.ContainsKey(named))
            {
                namingCount[named]++;
            }
        }

        return namingCount;
    }

    public static IEnumerable<string> SourceDirectoryNames(string testsRoot, string directoryPattern)
    {
        var repositoryRoot = Path.GetDirectoryName(testsRoot)
            ?? throw new InvalidOperationException(
                $"Could not determine the repository root from tests folder {testsRoot}.");
        var srcRoot = Path.Combine(repositoryRoot, "src");

        return Directory.EnumerateDirectories(srcRoot, directoryPattern)
            .Where(directory => Directory.EnumerateFiles(directory, "*.csproj").Any())
            .Select(Path.GetFileName)!;
    }

    public static IEnumerable<TestConfiguration> LoadEveryTestConfiguration(string testsRoot) =>
        Directory.EnumerateDirectories(testsRoot)
            .Select(projectFolder => (
                projectFolder,
                configurationFile: Path.Combine(
                    projectFolder, TestConfigurationLoader.ConfigurationFileName)))
            .Where(project => File.Exists(project.configurationFile))
            .Select(project => TestConfigurationLoader.Load(
                project.configurationFile, defaultDestinationFolder: project.projectFolder))
            .Where(configuration => configuration != null)
            .Select(configuration => configuration!);

    public static IReadOnlyList<string> Sorted(IEnumerable<string> values) =>
        values.OrderBy(value => value, StringComparer.Ordinal).ToList();

    private static string ContainingNamespace(string fullyQualifiedTypeName)
    {
        var lastDot = fullyQualifiedTypeName.LastIndexOf('.');
        return lastDot < 0 ? string.Empty : fullyQualifiedTypeName[..lastDot];
    }
}

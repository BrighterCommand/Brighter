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

/// <summary>
/// The naming count, repository reading and ordering the conformance audits share.
/// </summary>
internal static class AuditSupport
{
    /// <summary>
    /// Counts, for each of <paramref name="candidates"/>, the <paramref name="namingTypes"/> whose
    /// containing namespace equals it exactly - an exact comparison, not a prefix match.
    /// </summary>
    /// <param name="candidates">The names to count, de-duplicated by ordinal comparison.</param>
    /// <param name="namingTypes">The fully-qualified type names that may name a candidate.</param>
    /// <returns>Each candidate with the number of types that name it.</returns>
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

    /// <summary>
    /// Names the directories under the repository's <c>src</c> folder that match
    /// <paramref name="directoryPattern"/>.
    /// </summary>
    /// <param name="testsRoot">The repository's <c>tests</c> folder.</param>
    /// <param name="directoryPattern">The directory glob.</param>
    /// <returns>The matching directory names.</returns>
    public static IEnumerable<string> SourceDirectoryNames(string testsRoot, string directoryPattern)
    {
        var repositoryRoot = Path.GetDirectoryName(testsRoot)
            ?? throw new InvalidOperationException(
                $"Could not determine the repository root from tests folder {testsRoot}.");
        var srcRoot = Path.Combine(repositoryRoot, "src");

        return Directory.EnumerateDirectories(srcRoot, directoryPattern).Select(Path.GetFileName)!;
    }

    /// <summary>
    /// Loads the <c>test-configuration.json</c> of every project that is a direct child of
    /// <paramref name="testsRoot"/>.
    /// </summary>
    /// <param name="testsRoot">The repository's <c>tests</c> folder.</param>
    /// <returns>The configurations that loaded.</returns>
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

    /// <summary>
    /// Orders <paramref name="values"/> by ordinal comparison.
    /// </summary>
    /// <param name="values">The values to order.</param>
    /// <returns>The ordered values.</returns>
    public static IReadOnlyList<string> Sorted(IEnumerable<string> values) =>
        values.OrderBy(value => value, StringComparer.Ordinal).ToList();

    private static string ContainingNamespace(string fullyQualifiedTypeName)
    {
        var lastDot = fullyQualifiedTypeName.LastIndexOf('.');
        return lastDot < 0 ? string.Empty : fullyQualifiedTypeName[..lastDot];
    }
}

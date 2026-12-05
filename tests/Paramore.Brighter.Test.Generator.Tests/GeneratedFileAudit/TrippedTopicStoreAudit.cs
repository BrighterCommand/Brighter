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
/// Finds the outbox directories a set of trip store configurations names zero times, or more than
/// once - the audit that stops an outbox shipping without a trip store suite, or two configurations
/// disagreeing about which store type belongs to it.
/// </summary>
/// <remarks>
/// A pure predicate over the names it is handed - an outbox is a directory name, named by a store
/// type whose containing namespace equals it exactly. The comparison is exact equality, not a prefix
/// match: under a prefix comparison, <c>DynamoDB.V4</c>'s store type would also name <c>DynamoDB</c>.
/// <c>Paramore.Brighter.Outbox.Hosting</c> holds no store and is excluded by name. Reading the real
/// repository tree is a separate, thin concern - see <see cref="OfRepository"/>.
/// </remarks>
public sealed class TrippedTopicStoreAudit
{
    private const string HostingDirectory = "Paramore.Brighter.Outbox.Hosting";

    private TrippedTopicStoreAudit(
        IReadOnlyDictionary<string, int> namingCounts,
        IReadOnlyList<string> unconfigured,
        IReadOnlyList<string> configuredMoreThanOnce)
    {
        NamingCounts = namingCounts;
        Unconfigured = unconfigured;
        ConfiguredMoreThanOnce = configuredMoreThanOnce;
    }

    /// <summary>
    /// Every outbox directory the audit considered, with the number of store types that name it.
    /// Pins that a real set of outboxes was read - <see cref="Unconfigured"/> and
    /// <see cref="ConfiguredMoreThanOnce"/> being empty is the passing case, so neither can tell
    /// "nothing to report" apart from "nothing was audited".
    /// </summary>
    public IReadOnlyDictionary<string, int> NamingCounts { get; }

    /// <summary>
    /// Outbox directories no configured store type names.
    /// </summary>
    public IReadOnlyList<string> Unconfigured { get; }

    /// <summary>
    /// Outbox directories more than one configured store type names.
    /// </summary>
    public IReadOnlyList<string> ConfiguredMoreThanOnce { get; }

    /// <summary>
    /// Audits <paramref name="outboxDirectories"/> against <paramref name="configuredStoreTypes"/>.
    /// </summary>
    /// <param name="outboxDirectories">The outbox directory names to audit.</param>
    /// <param name="configuredStoreTypes">
    /// The fully-qualified <c>StoreType</c> of every configured trip store.
    /// </param>
    /// <returns>The audit.</returns>
    public static TrippedTopicStoreAudit Of(
        IEnumerable<string> outboxDirectories, IEnumerable<string> configuredStoreTypes)
    {
        var namingCount = outboxDirectories
            .Where(directory => !string.Equals(directory, HostingDirectory, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(directory => directory, _ => 0, StringComparer.Ordinal);

        foreach (var storeType in configuredStoreTypes)
        {
            var namedOutbox = ContainingNamespace(storeType);
            if (namingCount.ContainsKey(namedOutbox))
            {
                namingCount[namedOutbox]++;
            }
        }

        var unconfigured = Sorted(namingCount.Where(count => count.Value == 0).Select(count => count.Key));
        var configuredMoreThanOnce =
            Sorted(namingCount.Where(count => count.Value > 1).Select(count => count.Key));

        return new TrippedTopicStoreAudit(namingCount, unconfigured, configuredMoreThanOnce);
    }

    /// <summary>
    /// Audits every outbox under <c>src/</c> against every project's <c>test-configuration.json</c>
    /// under <paramref name="testsRoot"/>.
    /// </summary>
    /// <remarks>
    /// Only turns the repository tree into the names <see cref="Of"/> takes, reading each
    /// configuration through the generator's <see cref="TestConfigurationLoader"/>.
    /// </remarks>
    /// <param name="testsRoot">
    /// The repository's <c>tests</c> folder - see <see cref="GeneratedTreeAudit.LocateTestsRoot"/>.
    /// </param>
    /// <returns>The audit of the real repository tree.</returns>
    public static TrippedTopicStoreAudit OfRepository(string testsRoot)
    {
        var repositoryRoot = Path.GetDirectoryName(testsRoot)
            ?? throw new InvalidOperationException(
                $"Could not determine the repository root from tests folder {testsRoot}.");
        var srcRoot = Path.Combine(repositoryRoot, "src");

        var outboxDirectories = Directory
            .EnumerateDirectories(srcRoot, "Paramore.Brighter.Outbox.*")
            .Select(Path.GetFileName)!;

        var configuredStoreTypes = Directory.EnumerateDirectories(testsRoot)
            .Select(projectFolder => (
                projectFolder,
                configurationFile: Path.Combine(
                    projectFolder, TestConfigurationLoader.ConfigurationFileName)))
            .Where(project => File.Exists(project.configurationFile))
            .Select(project => TestConfigurationLoader.Load(
                project.configurationFile, defaultDestinationFolder: project.projectFolder))
            .Where(configuration => configuration != null)
            .SelectMany(configuration => StoreTypesOf(configuration!));

        return Of(outboxDirectories!, configuredStoreTypes);
    }

    private static IEnumerable<string> StoreTypesOf(TestConfiguration configuration)
    {
        if (configuration.TrippedTopicStore != null)
        {
            yield return configuration.TrippedTopicStore.StoreType;
        }

        foreach (var store in configuration.TrippedTopicStores?.Values ?? Enumerable.Empty<TrippedTopicStoreConfiguration>())
        {
            yield return store.StoreType;
        }
    }

    private static string ContainingNamespace(string fullyQualifiedTypeName)
    {
        var lastDot = fullyQualifiedTypeName.LastIndexOf('.');
        return lastDot < 0 ? string.Empty : fullyQualifiedTypeName[..lastDot];
    }

    private static IReadOnlyList<string> Sorted(IEnumerable<string> values) =>
        values.OrderBy(value => value, StringComparer.Ordinal).ToList();
}

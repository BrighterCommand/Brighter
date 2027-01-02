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
/// <c>Paramore.Brighter.Outbox.Hosting</c> holds no store and is excluded by name.
/// <c>Paramore.Brighter.Outbox.Oracle</c> is excluded by name until it has a store; remove it from the
/// exclusions and add it to the expected backends when it does. Reading the real
/// repository tree is a separate, thin concern - see <see cref="OfRepository"/>.
/// </remarks>
public sealed class TrippedTopicStoreAudit
{
    private static readonly string[] s_excludedDirectories =
    [
        "Paramore.Brighter.Outbox.Hosting",
        "Paramore.Brighter.Outbox.Oracle"
    ];

    private TrippedTopicStoreAudit(
        IReadOnlyList<string> auditedOutboxes,
        IReadOnlyList<string> unconfigured,
        IReadOnlyList<string> configuredMoreThanOnce)
    {
        AuditedOutboxes = auditedOutboxes;
        Unconfigured = unconfigured;
        ConfiguredMoreThanOnce = configuredMoreThanOnce;
    }

    /// <summary>
    /// Every outbox directory the audit considered. Pins that a real set of outboxes was read -
    /// <see cref="Unconfigured"/> and <see cref="ConfiguredMoreThanOnce"/> being empty is the passing
    /// case, so neither can be used to tell "nothing to report" apart from "nothing was audited".
    /// </summary>
    public IReadOnlyList<string> AuditedOutboxes { get; }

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
        var namingCount = AuditSupport.ExactNamespaceNamingCount(
            outboxDirectories.Where(directory => !s_excludedDirectories.Contains(directory, StringComparer.Ordinal)),
            configuredStoreTypes);

        var auditedOutboxes = AuditSupport.Sorted(namingCount.Keys);
        var unconfigured = AuditSupport.Sorted(namingCount.Where(count => count.Value == 0).Select(count => count.Key));
        var configuredMoreThanOnce =
            AuditSupport.Sorted(namingCount.Where(count => count.Value > 1).Select(count => count.Key));

        return new TrippedTopicStoreAudit(auditedOutboxes, unconfigured, configuredMoreThanOnce);
    }

    /// <summary>
    /// Audits <paramref name="outboxDirectories"/> against <paramref name="configurations"/>,
    /// extracting each configuration's store types with the same precedence as
    /// <see cref="Generators.TrippedTopicStoreGenerator"/>.
    /// </summary>
    /// <param name="outboxDirectories">The outbox directory names to audit.</param>
    /// <param name="configurations">The loaded test configurations to audit.</param>
    /// <returns>The audit.</returns>
    public static TrippedTopicStoreAudit Of(
        IEnumerable<string> outboxDirectories, IEnumerable<TestConfiguration> configurations) =>
        Of(outboxDirectories, configurations.SelectMany(StoreTypesOf));

    /// <summary>
    /// Audits every outbox under <c>src/</c> against every project's <c>test-configuration.json</c>
    /// under <paramref name="testsRoot"/>.
    /// </summary>
    /// <remarks>
    /// Only turns the repository tree into the names <see cref="Of(IEnumerable{string}, IEnumerable{string})"/> takes,
    /// reading each configuration through the generator's <see cref="TestConfigurationLoader"/>.
    /// </remarks>
    /// <param name="testsRoot">
    /// The repository's <c>tests</c> folder - see <see cref="GeneratedTreeAudit.LocateTestsRoot"/>.
    /// </param>
    /// <returns>The audit of the real repository tree.</returns>
    public static TrippedTopicStoreAudit OfRepository(string testsRoot)
    {
        var outboxDirectories = AuditSupport.SourceDirectoryNames(testsRoot, "Paramore.Brighter.Outbox.*");

        return Of(outboxDirectories, AuditSupport.LoadEveryTestConfiguration(testsRoot));
    }

    internal static IEnumerable<string> StoreTypesOf(TestConfiguration configuration)
    {
        if (configuration.TrippedTopicStore != null)
        {
            yield return configuration.TrippedTopicStore.StoreType;
            yield break;
        }

        if (configuration.TrippedTopicStores != null)
        {
            foreach (var store in configuration.TrippedTopicStores.Values)
            {
                yield return store.StoreType;
            }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that a provider's rejection keys are all empty or all filled, and that a
/// provider stamping nothing while its rejection-metadata cell (FR-8) claims Pass or Fixed is a
/// declared relaxation.
/// </summary>
/// <remarks>
/// A mixed key set passes the <c>StampsRejectionMetadata</c> guard and then fails deep in a generated
/// test on <c>ContainsKey("")</c>; an undeclared routing-only claim is never checked. See
/// <see cref="RejectionMetadataContractAudit"/>.
/// </remarks>
public class RejectionMetadataContractAuditTests
{

    [Fact]
    public void When_a_routing_only_provider_claims_fr8_should_fail_audit()
    {
        // Arrange
        var repo = BuildSyntheticRepo(
            providerKeys: AllEmptyKeys,
            fr8CellValue: "Pass");

        try
        {
            // Act
            var result = RejectionMetadataContractAudit.Audit(repo.RepoRoot, repo.LedgerPath);

            // Assert
            Assert.True(
                result.Violations.Any(v => v.Kind == "UndeclaredRoutingOnly"),
                "Expected an UndeclaredRoutingOnly violation for a provider that stamps no metadata " +
                $"while claiming FR-8 Pass, but got:\n{Format(result)}");
        }
        finally
        {
            Directory.Delete(repo.RepoRoot, recursive: true);
        }
    }

    [Fact]
    public void When_a_routing_only_provider_defers_fr8_should_pass_audit()
    {
        // Arrange
        var repo = BuildSyntheticRepo(
            providerKeys: AllEmptyKeys,
            fr8CellValue: "Deferred -> #4240 (sign-off: @iancooper)");

        try
        {
            // Act
            var result = RejectionMetadataContractAudit.Audit(repo.RepoRoot, repo.LedgerPath);

            // Assert
            Assert.False(
                result.Violations.Any(v => v.Kind == "UndeclaredRoutingOnly"),
                $"A Deferred FR-8 cell claims nothing, so it needs no relaxation:\n{Format(result)}");
        }
        finally
        {
            Directory.Delete(repo.RepoRoot, recursive: true);
        }
    }

    [Fact]
    public void When_a_provider_fills_only_some_rejection_keys_should_fail_audit()
    {
        // Arrange
        var repo = BuildSyntheticRepo(
            providerKeys: """
                          string.Empty,
                                  "originalMessageType",
                                  "rejectionReason",
                                  "rejectionMessage",
                                  "rejectionTimestamp"
                          """,
            fr8CellValue: "Pass");

        try
        {
            // Act
            var result = RejectionMetadataContractAudit.Audit(repo.RepoRoot, repo.LedgerPath);

            // Assert
            Assert.True(
                result.Violations.Any(v => v.Kind == "MixedRejectionKeys"),
                $"Expected a MixedRejectionKeys violation for a partly-filled key set:\n{Format(result)}");
        }
        finally
        {
            Directory.Delete(repo.RepoRoot, recursive: true);
        }
    }

    [Fact]
    public void When_a_provider_stamps_every_rejection_key_should_pass_audit()
    {
        // Arrange
        var repo = BuildSyntheticRepo(
            providerKeys: AllFilledKeys,
            fr8CellValue: "Pass");

        try
        {
            // Act
            var result = RejectionMetadataContractAudit.Audit(repo.RepoRoot, repo.LedgerPath);

            // Assert
            Assert.Empty(result.Violations);
        }
        finally
        {
            Directory.Delete(repo.RepoRoot, recursive: true);
        }
    }


    [Fact]
    public void When_auditing_the_real_tree_every_routing_only_provider_should_be_a_declared_relaxation()
    {
        // Arrange
        var repoRoot = FindRepoRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("Could not locate the repo root.");

        var ledgerPath = Path.Combine(repoRoot, "specs",
            "0036-universal-transport-conformance-tests", "conformance-status.md");

        // Act
        var result = RejectionMetadataContractAudit.Audit(repoRoot, ledgerPath);

        // Assert
        Assert.True(result.ProvidersScanned > 0,
            "The audit found no gateway providers to scan - the discovery path is wrong.");

        Assert.True(result.RoutingOnlyProvidersFound > 0,
            "The audit found no routing-only providers. RMQ and Azure Service Bus dead-letter " +
            "natively and stamp nothing, so finding none means the key extraction is broken.");

        Assert.True(result.Violations.Count == 0,
            $"{result.Violations.Count} rejection-metadata contract violation(s):\n{Format(result)}");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private const string AllEmptyKeys = """
                                        string.Empty,
                                                string.Empty,
                                                string.Empty,
                                                string.Empty,
                                                string.Empty
                                        """;

    private const string AllFilledKeys = """
                                         "originalTopic",
                                                 "originalMessageType",
                                                 "rejectionReason",
                                                 "rejectionMessage",
                                                 "rejectionTimestamp"
                                         """;

    private static string Format(RejectionContractResult result) =>
        result.Violations.Count == 0
            ? "  (no violations)"
            : string.Join("\n", result.Violations.Select(v => $"  [{v.Kind}] {v.LedgerKey}: {v.Detail}"));

    private static (string RepoRoot, string LedgerPath) BuildSyntheticRepo(
        string providerKeys,
        string fr8CellValue)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"rejection-contract-canary-{Guid.NewGuid():N}");

        const string ledgerKey = "Canary / Config";
        const string providerType = "CanaryMessageGatewayProvider";

        var projectDir = Path.Combine(repoRoot, "tests", "Paramore.Brighter.Canary.Tests");
        var gatewayDir = Path.Combine(projectDir, "MessagingGateway");
        Directory.CreateDirectory(gatewayDir);

        File.WriteAllText(Path.Combine(projectDir, "test-configuration.json"), $$"""
            {
              "Namespace": "Paramore.Brighter.Canary.Tests",
              "MessagingGateway": {
                "MessageGatewayProvider": "Paramore.Brighter.Canary.Tests.MessagingGateway.{{providerType}}",
                "LedgerKey": "{{ledgerKey}}"
              }
            }
            """);

        File.WriteAllText(Path.Combine(gatewayDir, $"{providerType}.cs"), $$"""
            namespace Paramore.Brighter.Canary.Tests.MessagingGateway;

            public sealed class {{providerType}}
            {
                public RejectionMetadataKeys RejectionMetadataKeys =>
                    new RejectionMetadataKeys(
                        {{providerKeys}}
                    );
            }
            """);

        var specDir = Path.Combine(repoRoot, "specs", "0036-universal-transport-conformance-tests");
        Directory.CreateDirectory(specDir);
        var ledgerPath = Path.Combine(specDir, "conformance-status.md");
        File.WriteAllText(ledgerPath,
            "## Conformance Matrix\n\n" +
            "| Configuration | FR-2 | FR-4 | FR-8 |\n" +
            "|---|---|---|---|\n" +
            $"| {ledgerKey} | Pass | Pass | {fr8CellValue} |\n");

        return (repoRoot, ledgerPath);
    }

    private static string? FindRepoRoot(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "tests", "Paramore.Brighter.Kafka.Tests")))
                return dir.FullName;
            dir = dir.Parent;
        }

        return null;
    }
}

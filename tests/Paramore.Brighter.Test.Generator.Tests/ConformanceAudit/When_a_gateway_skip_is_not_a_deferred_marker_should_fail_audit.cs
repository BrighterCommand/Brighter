using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that every messaging-gateway Skip is a "Deferred: #&lt;n&gt;" marker
/// (ADR 0067, <em>Implementation Approach</em> step 7).
/// </summary>
/// <remarks>
/// A bare or reasonless Skip is a silent deferral with no auditable issue link.
/// </remarks>
public class GatewaySkipConventionAuditTests
{

    [Fact]
    public void When_skip_value_is_deferred_with_real_digits_should_be_conforming()
    {
        // Arrange
        const string conformingValue = "Deferred: #1234 — behaviour not yet conformant for Transport / Gateway (maintainer sign-off)";

        // Act
        var isConforming = GatewaySkipConventionAudit.IsConformingSkipValue(conformingValue);

        // Assert
        Assert.True(isConforming, $"Expected '{conformingValue}' to be a conforming Deferred marker.");
    }

    [Fact]
    public void When_skip_value_is_bare_reason_should_fail_audit()
    {
        // Arrange
        const string bareValue = "flaky";

        // Act
        var isConforming = GatewaySkipConventionAudit.IsConformingSkipValue(bareValue);

        // Assert
        Assert.False(isConforming, $"Expected '{bareValue}' to fail the Deferred marker audit.");
    }

    [Fact]
    public void When_skip_value_is_empty_should_fail_audit()
    {
        // Arrange
        const string emptyValue = "";

        // Act
        var isConforming = GatewaySkipConventionAudit.IsConformingSkipValue(emptyValue);

        // Assert
        Assert.False(isConforming, $"Expected an empty Skip value to fail the Deferred marker audit.");
    }

    [Fact]
    public void When_skip_value_is_deferred_with_placeholder_NNNN_not_digits_should_fail_audit()
    {
        // Arrange
        const string placeholderValue = "Deferred: #NNNN — behaviour not yet conformant for Transport (maintainer sign-off)";

        // Act
        var isConforming = GatewaySkipConventionAudit.IsConformingSkipValue(placeholderValue);

        // Assert
        Assert.False(isConforming, $"Expected '{placeholderValue}' (NNNN placeholder) to fail the Deferred marker audit.");
    }

    [Fact]
    public void When_skip_value_says_deferred_but_has_no_issue_number_should_fail_audit()
    {
        // Arrange
        const string noNumberValue = "Deferred: no number";

        // Act
        var isConforming = GatewaySkipConventionAudit.IsConformingSkipValue(noNumberValue);

        // Assert
        Assert.False(isConforming, $"Expected '{noNumberValue}' to fail the Deferred marker audit.");
    }


    [Fact]
    public void When_scanning_in_tree_artifacts_every_gateway_skip_should_be_a_deferred_marker()
    {
        // Arrange
        var repoRoot = FindRepoRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException(
                "Could not locate repo root from AppContext.BaseDirectory. " +
                "Expected to walk up and find 'tests/Paramore.Brighter.Kafka.Tests'.");

        // Act
        var result = GatewaySkipConventionAudit.ScanTree(repoRoot);

        // Assert
        Assert.True(result.FilesScanned > 0,
            $"Scan found zero files under the in-tree artifact paths — " +
            $"the audit is vacuous. Check that the template and Generated paths still exist under:\n" +
            $"  {Path.Combine(repoRoot, "tools")}\n" +
            $"  {Path.Combine(repoRoot, "tests")}");

        Assert.True(result.ConformingSkipsFound > 0,
            $"Scan found {result.FilesScanned} file(s) but zero conforming 'Deferred: #<n>' markers. " +
            $"Either the generated copies have all been promoted (and this assertion needs updating) " +
            $"or the pattern regex is wrong — there are real Deferred markers in the tree.");

        Assert.True(result.Violations.Count == 0,
            $"{result.Violations.Count} messaging-gateway Skip violation(s) found " +
            $"(ADR 0067: every Skip must match 'Deferred: #<n>'):\n" +
            string.Join("\n", result.Violations.Select(v =>
                $"  {v.FilePath}:{v.LineNumber}  Skip = \"{v.SkipValue}\"")));
    }


    /// <summary>
    /// The live-tree fact can only prove the absence of violations, so it would pass if the scan
    /// matched nothing. This plants violations in a synthetic tree and proves the scan reports them.
    /// </summary>
    [Fact]
    public void When_scanning_a_tree_with_non_deferred_skips_should_report_them_as_violations()
    {
        // Arrange
        var repoRoot = Path.Combine(Path.GetTempPath(), $"skip-audit-canary-{Guid.NewGuid():N}");
        var templateDir = Path.Combine(
            repoRoot, "tools", "Paramore.Brighter.Test.Generator", "Templates", "MessagingGateway");
        var generatedDir = Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Canary.Tests", "MessagingGateway", "Generated", "Reactor");

        Directory.CreateDirectory(templateDir);
        Directory.CreateDirectory(generatedDir);

        try
        {
            PlantConformingMarker(templateDir);
            PlantBareReasonPlaceholderAndEmptySkips(generatedDir);

            // Act
            var result = GatewaySkipConventionAudit.ScanTree(repoRoot);

            // Assert
            Assert.Equal(2, result.FilesScanned);
            Assert.Equal(1, result.ConformingSkipsFound);
            Assert.Equal(
                new[] { "flaky", "Deferred: #NNNN — placeholder", "" },
                result.Violations.Select(v => v.SkipValue));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void PlantConformingMarker(string templateDir) =>
        File.WriteAllText(
            Path.Combine(templateDir, "conforming.cs.liquid"),
            "[Fact(Skip = \"Deferred: #4240 — not yet conformant\")]\n");

    private static void PlantBareReasonPlaceholderAndEmptySkips(string generatedDir) =>
        File.WriteAllText(
            Path.Combine(generatedDir, "When_a_canary_is_planted.cs"),
            "[Fact(Skip = \"flaky\")]\n" +
            "[Fact(Skip = \"Deferred: #NNNN — placeholder\")]\n" +
            "[Fact(Skip=\"\")]\n");

    private static string? FindRepoRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            var marker = Path.Combine(dir.FullName, "tests", "Paramore.Brighter.Kafka.Tests");
            if (Directory.Exists(marker))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing the two-direction cross-check between Deferred Skip markers and ledger
/// cells (ADR 0067, <em>Implementation Approach</em> step 7).
/// </summary>
/// <remarks>
/// Every Skip's issue number must have a Deferred ledger cell, and every Deferred cell must carry an
/// issue link and a sign-off. See <see cref="LedgerSkipCrossCheckAudit"/>.
/// </remarks>
public class LedgerSkipCrossCheckAuditTests
{

    [Fact]
    public void When_deferred_cell_has_both_issue_link_and_sign_off_should_be_valid()
    {
        // Arrange
        const string cell = "Deferred -> #4240 (sign-off: @iancooper)";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        Assert.True(isValid, $"Expected '{cell}' to be a valid Deferred cell.");
    }

    [Fact]
    public void When_deferred_cell_has_no_issue_link_should_be_invalid()
    {
        // Arrange
        const string cell = "Deferred (sign-off: @iancooper)";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        Assert.False(isValid,
            $"Expected '{cell}' (no issue link) to fail the Deferred cell validation.");
    }

    [Fact]
    public void When_deferred_cell_has_no_sign_off_should_be_invalid()
    {
        // Arrange
        const string cell = "Deferred -> #4240";

        // Act
        var isValid = LedgerSkipCrossCheckAudit.IsValidDeferredCell(cell);

        // Assert
        Assert.False(isValid,
            $"Expected '{cell}' (no sign-off) to fail the Deferred cell validation.");
    }


    [Fact]
    public void When_skip_has_no_matching_deferred_ledger_row_should_fail_audit()
    {
        // Arrange
        var repoRoot = BuildSyntheticRepo(
            ledgerCells: ["Deferred -> #4240 (sign-off: @iancooper)"],
            skipValues:  ["Deferred: #9999 — no matching ledger row for this number"]);

        try
        {
            var ledgerPath = SyntheticLedgerPath(repoRoot);

            // Act
            var result = LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, ledgerPath);

            // Assert
            Assert.True(
                result.Violations.Any(v => v.Kind == "SkipWithoutLedgerRow"),
                $"Expected a SkipWithoutLedgerRow violation for #9999 but got:\n" +
                FormatViolations(result.Violations));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void When_deferred_ledger_cell_has_no_issue_link_should_fail_audit()
    {
        // Arrange
        var repoRoot = BuildSyntheticRepo(
            ledgerCells: ["Deferred (sign-off: @iancooper)"],
            skipValues:  []);

        try
        {
            var ledgerPath = SyntheticLedgerPath(repoRoot);

            // Act
            var result = LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, ledgerPath);

            // Assert
            Assert.True(
                result.Violations.Any(v => v.Kind == "LedgerMissingField"),
                $"Expected a LedgerMissingField violation for a Deferred cell without an issue link but got:\n" +
                FormatViolations(result.Violations));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void When_deferred_ledger_cell_has_no_sign_off_should_fail_audit()
    {
        // Arrange
        var repoRoot = BuildSyntheticRepo(
            ledgerCells: ["Deferred -> #4240"],
            skipValues:  []);

        try
        {
            var ledgerPath = SyntheticLedgerPath(repoRoot);

            // Act
            var result = LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, ledgerPath);

            // Assert
            Assert.True(
                result.Violations.Any(v => v.Kind == "LedgerMissingField"),
                $"Expected a LedgerMissingField violation for a Deferred cell without a sign-off but got:\n" +
                FormatViolations(result.Violations));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }


    [Fact]
    public void When_cross_checking_live_tree_against_ledger_every_skip_should_have_a_matching_ledger_row()
    {
        // Arrange
        var repoRoot = FindRepoRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException(
                "Could not locate repo root from AppContext.BaseDirectory. " +
                "Expected to walk up and find 'tests/Paramore.Brighter.Kafka.Tests'.");

        var ledgerPath = Path.Combine(repoRoot, "specs",
            "0036-universal-transport-conformance-tests", "conformance-status.md");

        Assert.True(File.Exists(ledgerPath),
            $"Conformance ledger not found at expected path:\n  {ledgerPath}");

        // Act
        var result = LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, ledgerPath);

        // Assert
        Assert.True(result.LedgerDataRowsFound > 0,
            $"The ledger parser found no matrix data rows — either the parser is broken " +
            $"or the '| Configuration |' header row has moved. Ledger: {ledgerPath}");

        Assert.True(result.DeferredCellsFound > 0,
            $"The ledger parser found {result.LedgerDataRowsFound} data row(s) but zero " +
            $"Deferred cells. The real ledger has many Deferred cells — the parser regex " +
            $"is likely wrong, or all deferrals have been resolved (unlikely at this stage).");

        Assert.True(result.DistinctSkipIssueNumbers > 0,
            $"The tree scan found no 'Deferred: #<n>' Skip markers in the in-tree generated " +
            $"or template artifacts. Either the scan paths are wrong or all deferred tests have " +
            $"been promoted — in which case this assertion should be updated.");

        Assert.True(result.Violations.Count == 0,
            $"{result.Violations.Count} cross-check violation(s) found " +
            $"(ADR 0067: every Skip must have a matching Deferred ledger row; every Deferred " +
            $"ledger cell must carry an issue link and a sign-off entry):\n" +
            FormatViolations(result.Violations));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string BuildSyntheticRepo(
        IReadOnlyList<string> ledgerCells,
        IReadOnlyList<string> skipValues)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"ledger-crosscheck-canary-{Guid.NewGuid():N}");

        WriteLedger(repoRoot, ledgerCells);
        WriteGeneratedSkips(repoRoot, skipValues);
        CreateEmptyTemplateRoot(repoRoot);

        return repoRoot;
    }

    // ConformanceLedger recognises the matrix by its FR-2 + FR-4 column pair, so FR-4 is present,
    // with Pass cells that contribute nothing to the Deferred sweep.
    private static void WriteLedger(string repoRoot, IReadOnlyList<string> ledgerCells)
    {
        var specDir = Path.Combine(repoRoot, "specs",
            "0036-universal-transport-conformance-tests");
        Directory.CreateDirectory(specDir);

        var dataRows = string.Join(
            "\n", ledgerCells.Select(c => $"| Canary / Config | {c} | Pass |"));
        File.WriteAllText(
            Path.Combine(specDir, "conformance-status.md"),
            "## Conformance Matrix\n\n" +
            "| Configuration | FR-2 | FR-4 |\n" +
            "|---|---|---|\n" +
            dataRows + "\n");
    }

    private static void WriteGeneratedSkips(string repoRoot, IReadOnlyList<string> skipValues)
    {
        var generatedDir = Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Canary.Tests",
            "MessagingGateway", "Generated", "Reactor");
        Directory.CreateDirectory(generatedDir);

        if (skipValues.Count > 0)
        {
            File.WriteAllText(
                Path.Combine(generatedDir, "When_a_canary_skip.cs"),
                string.Join("\n", skipValues.Select(v => $"[Fact(Skip = \"{v}\")]")) + "\n");
        }
    }

    // The scan must find its template root, so that a missing root is never miscounted.
    private static void CreateEmptyTemplateRoot(string repoRoot) =>
        Directory.CreateDirectory(Path.Combine(
            repoRoot, "tools", "Paramore.Brighter.Test.Generator",
            "Templates", "MessagingGateway"));

    private static string SyntheticLedgerPath(string repoRoot) =>
        Path.Combine(repoRoot, "specs",
            "0036-universal-transport-conformance-tests", "conformance-status.md");

    private static string FormatViolations(IReadOnlyList<LedgerCrossCheckViolation> violations) =>
        violations.Count == 0
            ? "  (none)"
            : string.Join("\n", violations.Select(v => $"  [{v.Kind}] {v.Detail}"));

    private static string? FindRepoRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "tests", "Paramore.Brighter.Kafka.Tests")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}

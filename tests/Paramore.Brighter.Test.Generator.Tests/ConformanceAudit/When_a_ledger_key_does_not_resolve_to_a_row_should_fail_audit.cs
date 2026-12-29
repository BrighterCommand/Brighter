using System;
using System.IO;
using System.Linq;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that every wired configuration's ledger lookup resolves to a row, a column
/// and a recognised cell value.
/// </summary>
/// <remarks>
/// The lookup fails open to <em>run, no Skip</em>, so a misspelled <c>LedgerKey</c>, a renamed row
/// or a hand-typed cell would silently un-skip a behaviour. See
/// <see cref="LedgerSkipCrossCheckAudit.CheckLedgerResolution"/>.
/// </remarks>
public class LedgerResolutionAuditTests
{
    // Derived from CanonicalBehaviours, so a new canonical behaviour cannot leave the fixtures
    // describing a ledger the audit no longer expects.
    private static readonly string[] s_frColumns =
        CanonicalBehaviours.FR_COLUMN_BEHAVIOURS.Keys
            .OrderBy(column => int.Parse(column.Substring(3)))
            .ToArray();

    private static readonly string LEDGER_HEADER =
        "| Configuration | " + string.Join(" | ", s_frColumns) + " |\n"
        + "|---" + string.Concat(Enumerable.Repeat("|---", s_frColumns.Length)) + "|\n";

    private static readonly string ALL_PASS =
        string.Join(" | ", Enumerable.Repeat("Pass", s_frColumns.Length));

    private static string AllPassExceptFr16(string cellValue)
    {
        var cells = Enumerable.Repeat("Pass", s_frColumns.Length).ToArray();
        cells[Array.IndexOf(s_frColumns, "FR-16")] = cellValue;
        return string.Join(" | ", cells);
    }

    private static (string Header, string Cells) MatrixWithout(string omitted)
    {
        var kept = s_frColumns.Where(column => column != omitted).ToArray();
        return ("| Configuration | " + string.Join(" | ", kept) + " |\n"
                + "|---" + string.Concat(Enumerable.Repeat("|---", kept.Length)) + "|\n",
            string.Join(" | ", Enumerable.Repeat("Pass", kept.Length)));
    }

    [Test]
    public async Task When_a_ledger_key_does_not_resolve_to_a_row_should_fail_audit()
    {
        // Arrange
        using var tree = SyntheticLedgerTree.Create(
            declaredLedgerKey: "Canary / CanaryGatway",
            ledgerRowKey: "Canary / CanaryGateway",
            cellValues: ALL_PASS);

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(tree.RepoRoot, tree.LedgerPath);

        // Assert
        var violation = await Assert.That(result.Violations).HasSingleItem();
        await Assert.That(violation.Kind).IsEqualTo("UnresolvedLedgerKey");
        await Assert.That(violation.Detail).Contains("Canary / CanaryGatway");
    }

    [Test]
    public async Task When_a_canonical_fr_column_is_absent_from_the_matrix_should_fail_audit()
    {
        // Arrange
        var (header, cells) = MatrixWithout("FR-16");
        using var tree = SyntheticLedgerTree.Create(
            declaredLedgerKey: "Canary / CanaryGateway",
            ledgerRowKey: "Canary / CanaryGateway",
            cellValues: cells,
            header: header);

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(tree.RepoRoot, tree.LedgerPath);

        // Assert
        var violation = await Assert.That(result.Violations).HasSingleItem();
        await Assert.That(violation.Kind).IsEqualTo("MissingFrColumn");
        await Assert.That(violation.Detail).Contains("FR-16");
    }

    [Test]
    public async Task When_a_cell_carries_an_unrecognised_value_should_fail_audit()
    {
        // Arrange
        using var tree = SyntheticLedgerTree.Create(
            declaredLedgerKey: "Canary / CanaryGateway",
            ledgerRowKey: "Canary / CanaryGateway",
            cellValues: AllPassExceptFr16("probably fine"));

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(tree.RepoRoot, tree.LedgerPath);

        // Assert
        var violation = await Assert.That(result.Violations).HasSingleItem();
        await Assert.That(violation.Kind).IsEqualTo("UnrecognisedCellValue");
        await Assert.That(violation.Detail).Contains("probably fine");
    }

    [Test]
    public async Task When_a_wired_gateway_declares_no_ledger_key_should_fail_audit()
    {
        // Arrange
        using var tree = SyntheticLedgerTree.Create(
            declaredLedgerKey: null,
            ledgerRowKey: "Canary / CanaryGateway",
            cellValues: ALL_PASS);

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(tree.RepoRoot, tree.LedgerPath);

        // Assert
        var violation = await Assert.That(result.Violations).HasSingleItem();
        await Assert.That(violation.Kind).IsEqualTo("MissingLedgerKey");
        await Assert.That(result.ConfigurationsResolved).IsEqualTo(0);
    }

    [Test]
    public async Task When_every_declared_key_resolves_should_report_no_violation()
    {
        // Arrange
        using var tree = SyntheticLedgerTree.Create(
            declaredLedgerKey: "Canary / CanaryGateway",
            ledgerRowKey: "Canary / CanaryGateway",
            cellValues: ALL_PASS);

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(tree.RepoRoot, tree.LedgerPath);

        // Assert
        await Assert.That(result.Violations).IsEmpty();
        await Assert.That(result.ConfigurationsResolved).IsEqualTo(1);
        await Assert.That(result.CellsChecked).IsEqualTo(CanonicalBehaviours.TEMPLATE_FR_COLUMNS.Values.Distinct().Count());
    }

    [Test]
    public async Task When_checking_the_real_tree_every_declared_ledger_key_should_resolve_to_a_parseable_row()
    {
        // Arrange
        var repoRoot = TestRepository.FindRepoRoot();
        var ledgerPath = Path.Combine(
            repoRoot, "specs", "0036-universal-transport-conformance-tests", "conformance-status.md");

        // Act
        var result = LedgerSkipCrossCheckAudit.CheckLedgerResolution(repoRoot, ledgerPath);

        // Assert
        await Assert.That(result.ConfigurationsResolved).IsEqualTo(TestRepository.EXPECTED_WIRED_CONFIGURATION_COUNT);

        await Assert.That(result.Violations.Count == 0).IsTrue().Because("Configuration(s) whose ledger lookup fails open — the lookup returns \"no Skip\" for " +
            "an absent row, an absent column or an unrecognised cell, so these would run unskipped " +
            "with nothing reporting it:\n" +
            string.Join("\n", result.Violations.Select(v => $"  [{v.Kind}] {v.Detail}")));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private sealed class SyntheticLedgerTree : IDisposable
    {
        public string RepoRoot { get; private init; } = string.Empty;
        public string LedgerPath { get; private init; } = string.Empty;

        public static SyntheticLedgerTree Create(
            string? declaredLedgerKey,
            string ledgerRowKey,
            string cellValues,
            string? header = null)
        {
            var repoRoot = Path.Combine(Path.GetTempPath(), $"ledger-resolution-{Guid.NewGuid():N}");
            var projectDir = Path.Combine(repoRoot, "tests", "Paramore.Brighter.Canary.Tests");
            var ledgerDir = Path.Combine(repoRoot, "specs", "0036-universal-transport-conformance-tests");

            Directory.CreateDirectory(projectDir);
            Directory.CreateDirectory(ledgerDir);

            var ledgerKeyProperty = declaredLedgerKey == null
                ? string.Empty
                : $"\"LedgerKey\": \"{declaredLedgerKey}\"";

            File.WriteAllText(
                Path.Combine(projectDir, "test-configuration.json"),
                $$"""
                  {
                    "Namespace": "Paramore.Brighter.Canary.Tests",
                    "MessagingGateway": {
                      {{ledgerKeyProperty}}
                    }
                  }
                  """);

            var ledgerPath = Path.Combine(ledgerDir, "conformance-status.md");
            File.WriteAllText(ledgerPath, (header ?? LEDGER_HEADER) + $"| {ledgerRowKey} | {cellValues} |\n");

            return new SyntheticLedgerTree { RepoRoot = repoRoot, LedgerPath = ledgerPath };
        }

        public void Dispose() => Directory.Delete(RepoRoot, recursive: true);
    }
}

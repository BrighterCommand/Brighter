using System;
using System.IO;


namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that the cross-check throws on a ledger whose matrix cannot be read, rather
/// than reporting zero violations.
/// </summary>
/// <remarks>
/// Every cell of an unreadable ledger would resolve to "no Skip". See
/// <see cref="LedgerSkipCrossCheckAudit.CrossCheck"/>.
/// </remarks>
public class LedgerCrossCheckUnreadableLedgerTests
{
    [Test]
    public async System.Threading.Tasks.Task When_the_ledger_matrix_cannot_be_found_should_fail_the_cross_check_loudly()
    {
        // Arrange
        var repoRoot = BuildRepoWithLedger("# Conformance status\n\nNo matrix here.\n");

        try
        {
            // Act / Assert
            var exception = await Assert.That(() => LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, LedgerPath(repoRoot))).ThrowsExactly<InvalidOperationException>();

            await Assert.That(exception.Message).Contains("Could not find the conformance matrix");
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Test]
    public async System.Threading.Tasks.Task When_the_ledger_matrix_has_no_data_rows_should_fail_the_cross_check_loudly()
    {
        // Arrange
        var repoRoot = BuildRepoWithLedger(
            "# Conformance status\n\n| Configuration | FR-2 | FR-4 |\n|---|---|---|\n\nProse.\n");

        try
        {
            // Act / Assert
            var exception = await Assert.That(() => LedgerSkipCrossCheckAudit.CrossCheck(repoRoot, LedgerPath(repoRoot))).ThrowsExactly<InvalidOperationException>();

            await Assert.That(exception.Message).Contains("holds no data rows");
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string BuildRepoWithLedger(string ledgerContent)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"ledger-unreadable-canary-{Guid.NewGuid():N}");

        Directory.CreateDirectory(Path.GetDirectoryName(LedgerPath(repoRoot))!);
        File.WriteAllText(LedgerPath(repoRoot), ledgerContent);
        CreateScanRoots(repoRoot);

        return repoRoot;
    }

    // The tree side of the cross-check is irrelevant here, but its roots must exist so that a
    // missing directory is never what makes the test pass.
    private static void CreateScanRoots(string repoRoot)
    {
        Directory.CreateDirectory(Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Canary.Tests",
            "MessagingGateway", "Generated", "Reactor"));
        Directory.CreateDirectory(Path.Combine(
            repoRoot, "tools", "Paramore.Brighter.Test.Generator",
            "Templates", "MessagingGateway"));
    }

    private static string LedgerPath(string repoRoot) => Path.Combine(
        repoRoot, "specs", "0036-universal-transport-conformance-tests", "conformance-status.md");
}

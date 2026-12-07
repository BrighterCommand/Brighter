using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Runs the pump-coverage audit against the real repository, which is the point of it existing.
/// </summary>
/// <remarks>
/// The canary in <see cref="PumpCoverageAuditTests"/> runs against a synthetic tree; this test is
/// what fails the build when the <c>MessageDispatch</c> tests the ledger leans on are deleted or moved.
/// </remarks>
public class RealTreePumpCoverageTests
{
    [Fact]
    public void When_the_tree_loses_a_pump_behaviour_the_ledger_depends_on_should_fail_audit()
    {
        // Arrange
        var repoRoot = FindRepoRoot(AppContext.BaseDirectory);
        Assert.True(repoRoot is not null,
            "Could not locate the repository root; the audit cannot guard a tree it cannot find.");

        // Act
        var result = PumpCoverageAudit.CheckCoverage(repoRoot!);

        // Assert
        Assert.True(result.Violations.Count == 0,
            "The conformance ledger's validity is compositional: its gateway suite proves the "
            + "transport, and Core.Tests/MessageDispatch proves the pump. A behaviour below has "
            + "lost its covering test, so ledger cells now assert more than the tree proves. "
            + "Restore the test, or amend both PumpCoverageAudit.RequiredBehaviours and the "
            + "\"division of labour\" section of conformance-status.md to match reality.\n"
            + FormatViolations(result.Violations));
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    // Matches the repo-root discovery the other tree-walking tests use.
    private static string? FindRepoRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            var marker = Path.Combine(dir.FullName, "tests", "Paramore.Brighter.Core.Tests");
            if (Directory.Exists(marker))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static string FormatViolations(IReadOnlyList<PumpCoverageViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations.Select(v => $"  {v.Behaviour}\n    {v.Detail}"));
}

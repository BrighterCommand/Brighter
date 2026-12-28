using System.Collections.Generic;
using System.Linq;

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
    [Test]
    public async Task When_the_tree_loses_a_pump_behaviour_the_ledger_depends_on_should_fail_audit()
    {
        // Arrange
        var repoRoot = TestRepository.FindRepoRoot();

        // Act
        var result = PumpCoverageAudit.CheckCoverage(repoRoot);

        // Assert
        await Assert.That(result.Violations.Count == 0).IsTrue().Because("The conformance ledger's validity is compositional: its gateway suite proves the "
            + "transport, and Core.Tests/MessageDispatch proves the pump. A behaviour below has "
            + "lost its covering test, so ledger cells now assert more than the tree proves. "
            + "Restore the test, or amend both PumpCoverageAudit.RequiredBehaviours and the "
            + "\"division of labour\" section of conformance-status.md to match reality.\n"
            + FormatViolations(result.Violations));
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static string FormatViolations(IReadOnlyList<PumpCoverageViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations.Select(v => $"  {v.Behaviour}\n    {v.Detail}"));
}

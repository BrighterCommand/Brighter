#nullable enable

using System.Collections.Generic;
using System.Linq;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Runs the rejection-destination poll-contract audit against the real repository, which is the
/// point of it existing.
/// </summary>
/// <remarks>
/// The canary in <see cref="DeadLetterPollContractAuditTests"/> runs against a synthetic tree; this
/// test is what fails the build when a provider goes back to retrying inside its own helper.
/// </remarks>
public class RealTreePollContractTests
{
    [Test]
    public async Task When_the_tree_regains_an_internal_poll_loop_should_fail_audit()
    {
        // Arrange
        var repoRoot = TestRepository.FindRepoRoot();

        // Act
        var result = DeadLetterPollContractAudit.Audit(repoRoot);

        // Assert
        await Assert.That(result.HelpersScanned > 0).IsTrue().Because("The audit found no rejection-destination helpers at all. It is passing vacuously, "
            + "which is worse than failing: fix the scan before trusting this test.");

        await Assert.That(result.Violations.Count == 0).IsTrue().Because("A rejection-destination helper retries inside itself. That makes the generated test's "
            + "bounded loop decorative - the first call overruns its ceiling, so the loop never "
            + "runs a second iteration - and it makes every AC-20 absence check pay the helper's "
            + "full ceiling on every run, because the message it waits for is asserted never to "
            + "arrive. Attempt one bounded receive and return; leave the retry to the caller.\n"
            + FormatViolations(result.Violations));
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static string FormatViolations(IReadOnlyList<HelperPollViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations
                .GroupBy(v => v.Provider)
                .Select(g => $"  {g.Key}\n"
                             + string.Join("\n", g.Select(v => $"    {v.Helper}: {v.Kind} - {v.Detail}"))));
}

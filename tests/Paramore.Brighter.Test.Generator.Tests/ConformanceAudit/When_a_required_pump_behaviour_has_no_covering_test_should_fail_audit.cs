using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that the pump-side half of the conformance claim still exists.
/// </summary>
/// <remarks>
/// Deleting the pump tests in <c>Core.Tests/MessageDispatch</c> would leave every ledger cell green
/// while the composite claim stops being true. See <see cref="PumpCoverageAudit"/>.
/// </remarks>
public class PumpCoverageAuditTests
{
    [Fact]
    public void When_a_required_pump_behaviour_has_no_covering_test_should_fail_audit()
    {
        // Arrange
        var omitted = "requeue count threshold reached";
        var repoRoot = BuildSyntheticRepo(omitting: omitted);

        try
        {
            // Act
            var result = PumpCoverageAudit.CheckCoverage(repoRoot);

            // Assert
            Assert.True(
                result.Violations.Any(v =>
                    v.Kind == "PumpBehaviourNotCovered" && v.Behaviour == omitted),
                $"Expected a PumpBehaviourNotCovered violation for '{omitted}' but got:\n"
                + FormatViolations(result.Violations));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static string BuildSyntheticRepo(string omitting)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"pump-coverage-canary-{Guid.NewGuid():N}");

        var dispatchDir = Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Core.Tests", "MessageDispatch", "Reactor");
        Directory.CreateDirectory(dispatchDir);

        foreach (var behaviour in PumpCoverageAudit.RequiredBehaviours)
        {
            if (behaviour.Description == omitting)
            {
                continue;
            }

            File.WriteAllText(
                Path.Combine(dispatchDir, $"{behaviour.ExampleTestName}.cs"),
                "// synthetic canary file\n");
        }

        return repoRoot;
    }

    private static string FormatViolations(IReadOnlyList<PumpCoverageViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations.Select(v => $"  {v.Kind}: {v.Behaviour} — {v.Detail}"));
}

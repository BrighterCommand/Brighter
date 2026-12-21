using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing that a pump test the ledger leans on still asserts something.
/// </summary>
/// <remarks>
/// A covering test stripped of its assertions keeps its name and keeps passing, so a file-name match
/// alone would count it as coverage. See <see cref="PumpCoverageAudit"/>.
/// </remarks>
public class HollowedOutPumpTestAuditTests
{
    [Test]
    public async Task When_a_covering_pump_test_is_hollowed_out_should_fail_audit()
    {
        // Arrange
        var hollowed = "requeue count threshold reached";
        var repoRoot = BuildSyntheticRepo(hollowingTheProactorHalfOf: hollowed);

        try
        {
            // Act
            var result = PumpCoverageAudit.CheckCoverage(repoRoot);

            // Assert
            await Assert.That(result.Violations.Any(v =>
                    v.Kind == "PumpBehaviourCoverageHollowedOut"
                    && v.Behaviour == hollowed
                    && v.Detail.Contains("Proactor", StringComparison.Ordinal))).IsTrue().Because($"Expected a PumpBehaviourCoverageHollowedOut violation for '{hollowed}' but got:\n"
                + FormatViolations(result.Violations));

            await Assert.That(System.Linq.Enumerable.Any(result.Violations, v => v.Behaviour != hollowed)).IsFalse();
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static string BuildSyntheticRepo(string hollowingTheProactorHalfOf)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"pump-hollowed-canary-{Guid.NewGuid():N}");

        var dispatchDir = Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Core.Tests", "MessageDispatch");

        var reactorDir = Path.Combine(dispatchDir, "Reactor");
        var proactorDir = Path.Combine(dispatchDir, "Proactor");
        Directory.CreateDirectory(reactorDir);
        Directory.CreateDirectory(proactorDir);

        foreach (var behaviour in PumpCoverageAudit.RequiredBehaviours)
        {
            var proactorName = $"{behaviour.ExampleTestName}_async";

            WriteTest(reactorDir, behaviour.ExampleTestName, asserting: true);
            WriteTest(proactorDir, proactorName,
                asserting: behaviour.Description != hollowingTheProactorHalfOf);
        }

        return repoRoot;
    }

    private static void WriteTest(string directory, string testName, bool asserting) =>
        File.WriteAllText(
            Path.Combine(directory, $"{testName}.cs"),
            "public class CanaryTests\n"
            + "{\n"
            + "    [Test]\n"
            + $"    public void {testName}()\n"
            + "    {\n"
            + (asserting ? "        Assert.True(true);\n" : "        // assertions removed\n")
            + "    }\n"
            + "}\n");

    private static string FormatViolations(IReadOnlyList<PumpCoverageViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations.Select(v => $"  {v.Kind}: {v.Behaviour} — {v.Detail}"));
}

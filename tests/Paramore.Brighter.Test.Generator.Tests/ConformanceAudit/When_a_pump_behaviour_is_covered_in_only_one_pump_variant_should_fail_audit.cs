using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Audit tests enforcing Reactor/Proactor parity on the pump half of the conformance claim.
/// </summary>
/// <remarks>
/// A behaviour covered in only one pump tree satisfies half of what the ledger claims, and the
/// gateway suite cannot notice. See <see cref="PumpCoverageAudit"/>.
/// </remarks>
public class PumpVariantParityAuditTests
{
    [Test]
    public async Task When_a_pump_behaviour_is_covered_in_only_one_pump_variant_should_fail_audit()
    {
        // Arrange
        var strandedInReactor = "requeue count threshold reached";
        var repoRoot = BuildSyntheticRepo(withoutProactorHalfOf: strandedInReactor);

        try
        {
            // Act
            var result = PumpCoverageAudit.CheckCoverage(repoRoot);

            // Assert
            await Assert.That(result.Violations.Any(v =>
                    v.Kind == "PumpBehaviourVariantNotCovered"
                    && v.Behaviour == strandedInReactor
                    && v.Detail.Contains("Proactor", StringComparison.Ordinal))).IsTrue().Because($"Expected a PumpBehaviourVariantNotCovered violation naming the missing Proactor "
                + $"half of '{strandedInReactor}' but got:\n"
                + FormatViolations(result.Violations));

            await Assert.That(System.Linq.Enumerable.Any(result.Violations, v => v.Behaviour != strandedInReactor)).IsFalse();
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static string BuildSyntheticRepo(string withoutProactorHalfOf)
    {
        var repoRoot = Path.Combine(
            Path.GetTempPath(), $"pump-variant-parity-canary-{Guid.NewGuid():N}");

        var dispatchDir = Path.Combine(
            repoRoot, "tests", "Paramore.Brighter.Core.Tests", "MessageDispatch");

        var reactorDir = Path.Combine(dispatchDir, "Reactor");
        var proactorDir = Path.Combine(dispatchDir, "Proactor");
        Directory.CreateDirectory(reactorDir);
        Directory.CreateDirectory(proactorDir);

        foreach (var behaviour in PumpCoverageAudit.RequiredBehaviours)
        {
            WriteCoveringTest(reactorDir, behaviour.ExampleTestName);

            if (behaviour.Description != withoutProactorHalfOf)
            {
                WriteCoveringTest(proactorDir, $"{behaviour.ExampleTestName}_async");
            }
        }

        return repoRoot;
    }

    // Asserts, so that only the missing variant can be what the audit objects to.
    private static void WriteCoveringTest(string directory, string testName) =>
        File.WriteAllText(
            Path.Combine(directory, $"{testName}.cs"),
            $$"""
              public class {{"Canary"}}Tests
              {
                  [Test]
                  public async Task {{testName}}()
                  {
                      await Assert.That(true).IsTrue();
                  }
              }
              """);

    private static string FormatViolations(IReadOnlyList<PumpCoverageViolation> violations) =>
        violations.Count == 0
            ? "  (no violations reported)"
            : string.Join("\n", violations.Select(v => $"  {v.Kind}: {v.Behaviour} — {v.Detail}"));
}
